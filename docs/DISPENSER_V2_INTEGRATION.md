# Dispenser V2 integration and implementation report

## A. Baseline and scope

The reviewed commit, local master and fetched origin/master were all `f1d6863b2411ead43935edb3646767b94264263c`. There were no intervening commits. The local remote resolves to `NileTronixRepositories/NPark`. The work is on `feature/dispenser-v2`. This is a .NET 8 backend change. No client or firmware changes, dependency upgrades, merge or deployment are included.

Both 23 December 2026 hardware references were available locally as `NPark_Backend_v1.0.1.txt` and `NPark_QR_MQTT_v1.0.0.txt` without the duplicate-download suffix. Both describe the same schema 03 event and V2 QR. The new controller starts the relay pulse after local printing. It has no passage sensor. NPark treats a valid committed issuance as confirmed entry.

## B. Processing and component changes

| Step | Existing card flow | V2 paper flow |
|---|---|---|
| Hardware | Card pickup on schema 01. Schema 02 remains audit-only. | Generates the QR, prints, checks status, requests a relay pulse and reports schema 03. |
| Intake | Existing bounded MQTT subscriber, event codec and SQL event log | Same subscriber, 34-byte decoder and independent Unix UTC interpretation |
| Application ACK | After raw storage | After registration commit and verification of the recorded issuance |
| Entry | PendingEntryRequest, correlated B1 and hardware ACK for an eligible pickup | RegisterDispenserV2TicketCommand creates a confirmed Ticket and immutable identity. No pending entry, entrance gate operation, command or hardware ACK wait. |
| Camera | Latest eligible capture at receipt time | Latest eligible capture at the original entry time |
| Exit | Legacy identity and existing exit workflow | Full QR and parking scope resolve to the existing internal ticket GUID |

`ParkingEventPacketCodec` dispatches by schema. `ParkingEventStorage` stores raw data, checks byte-identical replay and coordinates post-commit ACKs. `ParkingEventProcessingService` recovers unacknowledged events in bounded batches. Schema 03 is excluded from all legacy gate processing. `EntryLprMatchingService` shares the existing retention and maximum-age policy. `TicketQrResolver` serves ScanTicket, text validation, the MQTT exit adapter and printable sanction receipts. The old unscoped HTTP ExitAck adapter keeps its fixed negative response and no longer performs an unused ticket lookup or logs a QR.

A verified issuance uses `Ticket.Create`, optional `SetVehicleNumber` and `ConfirmEntry`. EntryConfirmedAtUtc is the device UTC time. StartDate and ValidExitDate derive from that instant in Africa/Cairo. ReceivedAtUtc records backend receipt separately. The new ticket is a non-subscriber with no card, end date, price, sanctions or collections. It starts unpaid with Exit Pricing and an uncalculated base price. No age limit applies to offline registration.

A full facility cannot undo a physical entry. Registration logs the overage and the normal occupancy query counts the extra ticket. Other entry methods keep their capacity checks. TicketAdded and ticket invalidation run after commit, with no synthetic entry request ID. These notifications are best effort. Refresh from SQL after a missed notification.

### Existing finance and exit

The internal ticket GUID drives the existing pricing hierarchy, base payment, overnight policy, cashier attribution, settlements, reports and ticket archive. Each expired business day requires a confirmed positive payment from the configured sanction catalog. One payment renews validity to the current business date. No elapsed-day multiplier or reserved sanction ID was added. The existing payment key prevents duplicate renewal. Supervisor handover, membership finance and WholeDrawerOnly remain independent of exit eligibility.

An exit is revalidated under the existing reservation and finance locks. The configured completion mode still governs archive. Hardware mode needs a timely, correlated success ACK. Failed, timed-out and unknown terminal operations release reservations and preserve payments. A late ACK cannot reactivate the operation. HTTP replay keeps the request ID. A fresh attempt requires new request and command IDs. Database completion retries do not resend hardware commands. The existing archive service copies the ticket ID, original times, payment evidence and attachments. The separate identity and event survive active-row deletion.

## C. SQL Server and transaction boundaries

Migration `20261223132902_AddDispenserV2TicketIdentity` widens `ParkingHardwareEvents.RawPayload` from varbinary(31) to varbinary(34) and adds the following registry. There is no legacy backfill or financial schema change.

| DispenserV2TicketIdentity columns | SQL Server type and rule |
|---|---|
| Id | bigint IDENTITY, clustered primary key |
| TicketId, GateId, HardwareEventId | uniqueidentifier, historical references with no active-ticket FK |
| ParkingSystemConfigurationId | int greater than zero |
| ControllerId | int, 1–65535 |
| HardwareGateId | tinyint, 1–255 |
| TicketSequence | bigint, 1–4294967295 |
| OriginalQrBytes | binary(13), validated before persistence and defensively copied |
| EntryUtc, ReceivedAtUtc | datetime2(0), datetime2(3) respectively |

All fields are required. Unique indexes cover TicketId, HardwareEventId, (parking, controller, hardware gate, sequence), and (parking, original QR). A covering index beginning with ControllerId supports a bounded historical mapping lookup. A SQL trigger rejects updates and deletes. There is no registry CRUD endpoint, soft deletion or expiry. Down refuses to remove issued identities or truncate stored V2 frames.

1. Raw event persistence uses the existing global (ControllerId, EventId) unique index. EventId is the big-endian epoch followed by the sequence. The mapped entrance GUID is captured on receipt. A duplicate insert reloads the winning row in a fresh scope. A conflicting frame cannot replace it.
2. The serializable MediatR transaction takes the controller mapping lock, checks the existing event identity, revalidates the allowlist, gate, parking, Exit Pricing and system actor, then takes the existing admission lock. An already committed replay can be resolved before consulting the current mapping.
3. The camera match must be for this gate and controller, within retention and the optional configured age, at or before the reference instant. A newer unrelated capture cannot match delayed paper. An assigned latest capture never causes a search for an older vehicle. Serializable reads, rowversion, normalized vehicle locks and reservation checks prevent duplicate claims. Missing, reserved or conflicting vehicle information leaves the ticket unplated. The original capture and LPR archive paths stay intact.
4. `ReserveTicketIdentityAsync` checks pending, active and archived GUID prefixes. The transaction commits the ticket, capture claim, immutable identity and completed event together. On a mapped unique or concurrency conflict the pipeline rolls back, clears tracking and retries in a fresh scope. The worker retries transient failures with the existing backoff. A changed timestamp on an existing lane sequence is a conflict.
5. The subscriber rereads the committed event and identity, checks the full raw payload, QR and historical fields, then publishes outside SQL. ACK loss or a missing ACK timestamp allows safe replay. A completed event requires only verification and publication, including after archive. No payment, validity or entry time is reset.

## D. Wire and API contracts

Use MQTT 3.1.1 with individual client IDs, canonical decimal controller suffixes, QoS 1 and retain disabled. Use a complete binary frame per publish. Binary fields can contain 7B and 7D. All multi-byte wire integers below are unsigned big-endian.

| Topic | Direction and message |
|---|---|
| `parking/v1/event/{controllerId}` | Entrance to backend, 34-byte V2 report or an existing legacy event |
| `parking/v1/ack/{controllerId}` | Backend to entrance, application storage ACK |
| `publish/network/{controllerId}` | Reader to backend, exit QR capture |
| `sub/network/{controllerId}` | Backend to gate, existing 16-byte B1 open or B2 button lock |
| `ack/network/{controllerId}` | Gate to backend, 13-byte result with echoed 8-byte command ID |

| Event offsets | Required value |
|---|---|
| 0, 1–2 | 7B, controller ID matching the topic and QR |
| 3–6, 7–10 | EventEpoch equal to EntryUtc, EventSequence equal to TicketSequence |
| 11–14 | 03, physical gate number, 01 completed, 07 timestamp/status/relay flags |
| 15–18, 19 | EntryUtc repeated, 0D |
| 20–32, 33 | Original 13 QR bytes, 7D |

Success storage ACK copies offsets 0–10 unchanged and appends `00 7D`. MQTT PUBACK reports transport delivery only. Invalid, retained, incomplete, conflicted or unauthorized reports receive no positive application ACK. No new failure code was invented. Existing gate commands use `7B | controller(2) | command ID(8) | AE BE C1 | B1 or B2 | 7D`. Hardware result bytes 00, 01, 02 and 03 mean success, failed, busy and rejected. The audit found no executable legacy eight-byte gate command. The separate eight-byte heartbeat has no gate action.

### QR and reader

The 26 uppercase hexadecimal characters encode sequence (0–3), verification (4), version 02 (5), controller (6–7), physical gate (8) and Unix seconds (9–12). Sequence, controller and gate must be nonzero. Sum the four sequence bytes in UInt32, multiply by 12345, XOR with 0xAA and rotate left three bits. Hash the four little-endian result bytes with SHA-256 and use digest byte zero. This check covers the sequence only. The existing legacy algorithm is unchanged.

Protocol fixtures for controller 101, gate 1, sequence 42 and 2026-12-23 09:45:20 UTC (1798019120) follow. These are expected bytes from the references.

```text
QR     0000002AED020065016B2B9830
Event  7B00656B2B98300000002A030101076B2B98300D0000002AED020065016B2B98307D
ACK    7B00656B2B98300000002A007D
```

| Receipt QR | Base64 of decoded bytes |
|---|---|
| `000000016B020065016B2BAA33` | `AAAAAWsCAGUBayuqMw==` |
| `0000000261020065016B2BAA48` | `AAAAAmECAGUBayuqSA==` |

The existing reader sends direct QR text, optionally with CR/LF, a binary `7B | exit controller(2) | BD | QR | 7D` frame or its ASCII hex dump. QR data inside a frame may be binary (5 or 13 bytes) or text (10 or 26 hex characters). The topic and transport controller must agree with the mapped exit. The embedded V2 controller identifies the entrance. No reader changes are required by the backend protocol.

ScanTicket accepts Base64 of the decoded bytes. Text validation supports hex, case-sensitive Base64, legacy QR, plate and card lookup. A V2 lookup uses parking plus all original bytes. Neither its printed reference nor its internal GUID prefix substitutes for this lookup. Legacy resolution excludes V2 rows, including archives. An unknown or out-of-scope V2 scan returns `DispenserV2TicketNotSynchronized` with no ticket or operation. ScanTicket uses HTTP 409 ProblemDetails. Text validation returns HTTP 200 with a negative eligibility result. Rescan after synchronization. Archived V2 tickets return `TicketArchived`. See [API contract](API_CONTRACT_CHANGES.md) and [frontend handover](FRONTEND_INTEGRATION.md).

## E. Operations and trust boundary

- Run a distinct broker client ID per backend instance. Keep the configured host, port, authentication and TLS settings. The development reference is `192.168.1.40:1883`. Do not use it for automated tests. Use isolated network access and per-topic broker ACLs. A device must only publish its own events and responses. Disable retained physical commands.
- Enable `MqttParkingEvents` at SubscriptionQos 1 and verify the grant. A QoS 0 legacy card installation retains its existing intake. V2 reports delivered at QoS 0 cannot register. Set `AutomaticVisitorEntry.Enabled`, provision its existing SystemUserId and include each authorized controller in SupportedControllerIds. Disabled registration leaves valid paper events unacknowledged. Review the backlog before enabling processing.
- Map each unique controller to an entrance via its canonical decimal ControlIp. Match GateNumber to the physical HardwareGateId, not the relay number. Use the gate's parking configuration, Exit Pricing and the Africa/Cairo business timezone. Confirm the controller clock and seasonal offset. The device already converted the event to UTC. Use existing LprCapture options.
- Set `MqttHeartbeat.ExcludedControllerIds` to the installed lanes that do not support heartbeat. The default in appsettings.json is `[]`. Supply a list of unique integer controller IDs from 1 to 65535, or use indexed environment variables such as `MqttHeartbeat__ExcludedControllerIds__0`. Invalid values fail options validation. Exclusions are logged and affect only periodic heartbeat publication. Dashboard health uses hardware ACK evidence. There is no heartbeat-based health evaluator. Exclusion alone conveys no online or offline status. Commands, event intake, ACKs, gate operations and authorization remain enabled independently.
- Investigate persistent unacknowledged events promptly. A controller FIFO can block subsequent entries. Inspect the hardware event ID, processing status, receipt and device times, gate, controller, ticket sequence and FailureReasonCode in restricted SQL records and structured logs. `ParkingEventPayloadConflict`, `DispenserV2IdentityConflict`, `DispenserV2ControllerMappingConflict`, `EntranceControllerNotMapped`, `UnsupportedVisitorController`, `AutomaticVisitorEntryRequiresExitPricing` and `AutomaticVisitorSystemActorUnavailable` require operator investigation. A rejected report is held for review. Repeated delivery does not bypass rejection. Do not manufacture ACKs or open a barrier to repair synchronization.
- Drain all pending reports before changing any lane mapping. Preserve the controller ID and monotonically increasing sequence for its lifetime. A previously issued event is checked against its historical identity even after reassignment. An unseen report conflicting with a recorded lane is held. Use a new unused controller ID for a replacement with a reset counter. There is no historical mapping ledger predating the first receipt. Verify initial commissioning and outstanding offline records before reuse.
- Existing JWT, roles, gate occupancy, exit permission, parking scope and operational readiness checks remain in force. A QR checksum cannot authenticate the issuer, clock or physical action. The broker and configured controllers remain inside the trust boundary. Avoid including full QR content in operational logs.

### Deployment checklist

1. Back up SQL Server and verify restore. Record active ticket IDs, GUID prefixes, balances, reservations and pending controller queues.
2. Review the idempotent migration script against the installed schema. Rehearse on a restored copy, verify existing tickets and financial rows, and check event column width, constraints and indexes.
3. Drain controlled traffic and stop obsolete instances, overlapping IIS workers and incompatible MQTT consumers. An old worker can incorrectly acknowledge a raw V2 event.
4. Install compatible binaries and apply the additive migration using the existing migration process and `Database:ApplyMigrationsOnStartup` policy. Verify the migration history and previous active tickets.
5. Check broker isolation, per-client credentials, subscriptions and ACK readiness. Verify V1 card, subscriber, manual and exit behavior in a physically safe test setup.
6. Verify lane number, controller, user, pricing, heartbeat exclusions, local time, LPR window and queue state. With site authorization test live and offline entry, duplicate delivery, power loss, reader transport, payment, exit and archive. Enable physical V2 use only after site acceptance.

### Rollback

Stop new V2 issuance and preserve queued events, the registry, active tickets, archives and financial evidence. Prefer a compatible forward fix. Older binaries cannot resolve a V2 QR and their recovery workers are incompatible. Maintain compatible exit and processing capability until affected tickets are handled. Do not run Down on an issued system or restore a backup over later transactions. No site deployment or rollback was performed.

## F. Verification

The .NET 8 API Release build succeeded with 41 warnings and no errors. All 273 distinct tests passed across the regression and focused runs. The final 22-case V2 run passed with no skips. SQL Server used index seeks for all three representative queries against 20,000 synthetic keys. No environmental blocker remains for local testing.

See [executed commands, counts, SQL plans and simulator coverage](TEST_RESULTS.md). Physical controller, printer, sensor, reader and site network behavior require separate authorized acceptance.

## G. Findings and remaining risks

The approved optional heartbeat exclusion list is the only new configuration key. No additional gate type, mapping registry or V2 feature flag was introduced. No other business rule changes were required. Site-specific controller, user, pricing, physical gate number and heartbeat values must be verified before use.

| Classification | Finding and disposition |
|---|---|
| Critical | No known unresolved critical implementation defect. |
| High | Restore reported existing NU1903 advisories for SixLabors.ImageSharp 3.1.12. Review separately before rollout. Dependency upgrades were excluded from this change. |
| High | Hardware issuance lacks cryptographic authentication. Enforce the broker and commissioning controls above. Real lane behavior and clock settings are unverified. |
| Medium | An unresolved event can block firmware replay. Mapping history before the first observation cannot be reconstructed. Drain queues, investigate rejected events, and avoid counter or controller reuse. |
| Medium | The hardware document permits repeating an operation ID after a lost response. Approved NPark terminal-operation rules prohibit retransmission or reactivation. The existing backend behavior takes precedence. |
| Low | No passage sensor confirms actual entry. A confirmed V2 record reflects the approved completed issuance rule. Realtime notifications are best effort. |
| Improvement | Monitor rejected event age, registry growth and broker readiness. Review existing build warnings separately without upgrading dependencies in this task. |
