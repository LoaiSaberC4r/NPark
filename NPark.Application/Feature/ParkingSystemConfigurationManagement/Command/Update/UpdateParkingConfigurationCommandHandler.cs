using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.Extensions.Logging;
using NPark.Application.Abstraction.Security;
using NPark.Application.Shared.Dto;
using NPark.Application.Specifications.ParkingGateSpec;
using NPark.Application.Specifications.ParkingSystemConfigurationSpec;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.ParkingSystemConfigurationManagement.Command.Update
{
    public sealed class UpdateParkingConfigurationCommandHandler
        : ICommandHandler<UpdateParkingConfigurationCommand>
    {
        private readonly NPark.Application.Services.IEntryLock _locks;
        private readonly IGenericRepository<ParkingSystemConfiguration> _parkingSystemConfigurationRepository;
        private readonly IGenericRepository<ParkingGate> _parkingGateRepository;
        private readonly IGenericRepository<Ticket> _ticketRepository;
        private readonly IAuditLogger _auditLogger;
        private readonly ILogger<UpdateParkingConfigurationCommandHandler> _logger;
        private readonly IGenericRepository<User> _userRepository;
        private readonly IGenericRepository<ONVIFCameraSetting> _onvifCameraSettingRepository;

        public UpdateParkingConfigurationCommandHandler(
            NPark.Application.Services.IEntryLock locks,
            IGenericRepository<ParkingSystemConfiguration> parkingSystemConfigurationRepository,
            IGenericRepository<ParkingGate> parkingGateRepository,
            IGenericRepository<Ticket> ticketRepository,
            IAuditLogger auditLogger,
            ILogger<UpdateParkingConfigurationCommandHandler> logger,
            IGenericRepository<User> userRepository,
            IGenericRepository<ONVIFCameraSetting> onvifCameraSettingRepository)
        {
            _locks = locks;
            _parkingSystemConfigurationRepository = parkingSystemConfigurationRepository
                ?? throw new ArgumentNullException(nameof(parkingSystemConfigurationRepository));

            _parkingGateRepository = parkingGateRepository
                ?? throw new ArgumentNullException(nameof(parkingGateRepository));

            _ticketRepository = ticketRepository
                ?? throw new ArgumentNullException(nameof(ticketRepository));

            _auditLogger = auditLogger
                ?? throw new ArgumentNullException(nameof(auditLogger));

            _logger = logger
                ?? throw new ArgumentNullException(nameof(logger));

            _userRepository = userRepository
                ?? throw new ArgumentNullException(nameof(userRepository));

            _onvifCameraSettingRepository = onvifCameraSettingRepository
                ?? throw new ArgumentNullException(nameof(onvifCameraSettingRepository));
        }

        public async Task<Result> Handle(
            UpdateParkingConfigurationCommand request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (!await _locks.MappingAsync(cancellationToken))
                    return Result.Fail(Error.Conflict("Gate.MappingBusy", "Gate dispatch in progress."));
                // Same singleton key as GetParkingSystemConfigurationForUpdateSpecification.
                if (!await _locks.AdmissionAsync(1, cancellationToken))
                    return Result.Fail(NPark.Application.Services.IAdmissionCapacity.Busy);
                var spec = new GetParkingSystemConfigurationForUpdateSpecification();

                var configuration = await _parkingSystemConfigurationRepository
                    .FirstOrDefaultWithSpecAsync(spec, cancellationToken);

                if (configuration is null)
                {
                    return await CreateConfigurationAsync(request, cancellationToken);
                }

                return await UpdateConfigurationAsync(configuration, request, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("UpdateParkingConfiguration operation was canceled.");
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error while updating parking configuration.");

                return Result.Fail(
                    new Error(
                        Code: "ParkingConfiguration.Update.Unexpected",
                        Message: ErrorMessage.ParkingConfiguration_Update_Unexpected,
                        Type: ErrorType.Infrastructure));
            }
        }

        private async Task<Result> CreateConfigurationAsync(
            UpdateParkingConfigurationCommand request,
            CancellationToken cancellationToken)
        {
            var gracePeriod = request.gracePeriodMinutes.HasValue
                ? TimeSpan.FromMinutes(request.gracePeriodMinutes.Value)
                : (TimeSpan?)null;

            var configuration = ParkingSystemConfiguration.Create(
                entryGatesCount: request.EntryGatesCount,
                exitGatesCount: request.ExitGatesCount,
                allowedParkingSlots: request.AllowedParkingSlots,
                priceType: request.PriceType,
                vehiclePassengerData: request.VehiclePassengerData,
                printType: request.PrintType,
                dateTimeFlag: request.DateTimeFlag,
                ticketIdFlag: request.TicketIdFlag,
                feesFlag: request.FeesFlag,
                gracePeriod: gracePeriod);

            await _parkingSystemConfigurationRepository.AddAsync(configuration, cancellationToken);
            await _parkingSystemConfigurationRepository.SaveChangesAsync(cancellationToken);

            var addEntryGatesResult = await AddNewGatesAsync(
                configurationId: configuration.Id,
                gateInfos: request.EntryGates,
                gateType: GateType.Entrance,
                cancellationToken: cancellationToken);

            if (addEntryGatesResult.IsFailure)
            {
                return addEntryGatesResult;
            }

            var addExitGatesResult = await AddNewGatesAsync(
                configurationId: configuration.Id,
                gateInfos: request.ExitGates,
                gateType: GateType.Exit,
                cancellationToken: cancellationToken);

            if (addExitGatesResult.IsFailure)
            {
                return addExitGatesResult;
            }

            await _parkingGateRepository.SaveChangesAsync(cancellationToken);

            await SafeAuditAsync(
                eventName: "CreateParkingSystemConfiguration",
                statusCode: 201,
                request: request,
                configurationId: configuration.Id,
                cancellationToken: cancellationToken);

            _logger.LogInformation(
                "Parking system configuration created successfully. ConfigurationId: {ConfigurationId}",
                configuration.Id);

            return Result.Ok();
        }

        private async Task<Result> UpdateConfigurationAsync(
            ParkingSystemConfiguration configuration,
            UpdateParkingConfigurationCommand request,
            CancellationToken cancellationToken)
        {
            var gracePeriod = request.gracePeriodMinutes.HasValue
                ? TimeSpan.FromMinutes(request.gracePeriodMinutes.Value)
                : (TimeSpan?)null;

            configuration.Update(
                entryGatesCount: request.EntryGatesCount,
                exitGatesCount: request.ExitGatesCount,
                allowedParkingSlots: request.AllowedParkingSlots,
                priceType: request.PriceType,
                vehiclePassengerData: request.VehiclePassengerData,
                printType: request.PrintType,
                dateTimeFlag: request.DateTimeFlag,
                ticketIdFlag: request.TicketIdFlag,
                feesFlag: request.FeesFlag,
                gracePeriod: gracePeriod);

            await _parkingSystemConfigurationRepository.SaveChangesAsync(cancellationToken);

            var gateSpec = new GetParkingGateBySystemConfiguration(configuration.Id);

            var existingGates = (await _parkingGateRepository
                    .ListWithSpecAsync(gateSpec, cancellationToken))
                .ToList();

            var requestedGateIds = request.EntryGates
                .Concat(request.ExitGates)
                .Where(g => g.GateId.HasValue)
                .Select(g => g.GateId!.Value)
                .ToHashSet();

            var gatesToDelete = existingGates
                .Where(g => !requestedGateIds.Contains(g.Id))
                .ToList();

            foreach (var gate in gatesToDelete)
            {
                var hasTickets = await _ticketRepository.IsExistAsync(
                    t => t.GateId == gate.Id,
                    cancellationToken);

                if (hasTickets)
                {
                    return Result.Fail(
                        new Error(
                            Code: "Gate.HasTickets",
                            Message: ErrorMessage.Gate_HasTickets,
                            Type: ErrorType.Conflict));
                }
            }

            if (gatesToDelete.Count > 0)
            {
                _parkingGateRepository.DeleteRange(gatesToDelete);
                await _parkingGateRepository.SaveChangesAsync(cancellationToken);
            }

            existingGates = (await _parkingGateRepository
                    .ListWithSpecAsync(gateSpec, cancellationToken))
                .ToList();

            var existingGateById = existingGates
                .ToDictionary(g => g.Id, g => g);

            var updateEntryResult = await UpdateExistingGatesAsync(
                existingGateById: existingGateById,
                gateInfos: request.EntryGates,
                gateType: GateType.Entrance,
                cancellationToken: cancellationToken);

            if (updateEntryResult.IsFailure)
            {
                return updateEntryResult;
            }

            var updateExitResult = await UpdateExistingGatesAsync(
                existingGateById: existingGateById,
                gateInfos: request.ExitGates,
                gateType: GateType.Exit,
                cancellationToken: cancellationToken);

            if (updateExitResult.IsFailure)
            {
                return updateExitResult;
            }

            await _parkingGateRepository.SaveChangesAsync(cancellationToken);

            var addNewEntryGatesResult = await AddNewGatesAsync(
                configurationId: configuration.Id,
                gateInfos: request.EntryGates.Where(g => !g.GateId.HasValue),
                gateType: GateType.Entrance,
                cancellationToken: cancellationToken);

            if (addNewEntryGatesResult.IsFailure)
            {
                return addNewEntryGatesResult;
            }

            var addNewExitGatesResult = await AddNewGatesAsync(
                configurationId: configuration.Id,
                gateInfos: request.ExitGates.Where(g => !g.GateId.HasValue),
                gateType: GateType.Exit,
                cancellationToken: cancellationToken);

            if (addNewExitGatesResult.IsFailure)
            {
                return addNewExitGatesResult;
            }

            await _parkingGateRepository.SaveChangesAsync(cancellationToken);

            await SafeAuditAsync(
                eventName: "UpdateParkingSystemConfiguration",
                statusCode: 200,
                request: request,
                configurationId: configuration.Id,
                cancellationToken: cancellationToken);

            _logger.LogInformation(
                "Parking system configuration updated successfully. ConfigurationId: {ConfigurationId}",
                configuration.Id);

            return Result.Ok();
        }

        private async Task<Result> AddNewGatesAsync(
            int configurationId,
            IEnumerable<GateInfo> gateInfos,
            GateType gateType,
            CancellationToken cancellationToken)
        {
            var gateInfoList = gateInfos.ToList();

            var duplicateGateNumberInRequest = gateInfoList
                .GroupBy(g => g.GateNumber)
                .FirstOrDefault(g => g.Count() > 1);

            if (duplicateGateNumberInRequest is not null)
            {
                return Result.Fail(
                    new Error(
                        Code: "Gate.DuplicateGateNumberInRequest",
                        Message: string.Format(
                            ErrorMessage.Gate_DuplicateGateNumberInRequest,
                            duplicateGateNumberInRequest.Key,
                            gateType),
                        Type: ErrorType.Validation));
            }

            foreach (var gateInfo in gateInfoList)
            {
                var validationResult = await ValidateGateInfoAsync(
                    gateInfo,
                    gateType,
                    cancellationToken);

                if (validationResult.IsFailure)
                {
                    return validationResult;
                }

                var alreadyExists = await _parkingGateRepository.IsExistAsync(
                    g => g.GateNumber == gateInfo.GateNumber &&
                         g.GateType == gateType,
                    cancellationToken);

                if (alreadyExists)
                {
                    return Result.Fail(
                        new Error(
                            Code: "Gate.DuplicateGateNumberForType",
                            Message: string.Format(
                                ErrorMessage.Gate_DuplicateGateNumberForType_MissingGateId,
                                gateInfo.GateNumber,
                                gateType),
                            Type: ErrorType.Conflict));
                }

                var onvifCameraSettingId = await CreateOrUpdateOnvifCameraSettingAsync(
                    gateInfo.ONVIFCameraSetting,
                    existingCameraSettingId: null,
                    cancellationToken);

                var parkingGate = ParkingGate.Create(
                    gateNumber: gateInfo.GateNumber,
                    gateType: gateType,
                    parkingSystemConfigurationId: configurationId,
                    lprIp: gateInfo.LprIp,
                    pcIp: gateInfo.PcIp,
                    controlIp: gateInfo.ControlIp,
                    onvifCameraSettingId: onvifCameraSettingId,
                    hasQrPrinterName: gateInfo.HasQrPrinterName,
                    qrPrinterName: gateInfo.QrPrinterName,
                    hasReceiptPrinterName: gateInfo.HasReceiptPrinterName,
                    receiptPrinterName: gateInfo.ReceiptPrinterName);

                parkingGate.UpdateGateInfo(
                    gateNumber: gateInfo.GateNumber,
                    gateType: gateType,
                    lprIp: gateInfo.LprIp,
                    pcIp: gateInfo.PcIp,
                    controlIp: gateInfo.ControlIp,
                    onvifCameraSettingId: onvifCameraSettingId,
                    isAssigned: gateInfo.IsAssigned,
                    assignedTo: gateInfo.IsAssigned ? gateInfo.AssignedTo : null,
                    hasScanner: gateInfo.HasScanner!.Value,
                    hasQrPrinterName: gateInfo.HasQrPrinterName,
                    qrPrinterName: gateInfo.QrPrinterName,
                    hasReceiptPrinterName: gateInfo.HasReceiptPrinterName,
                    receiptPrinterName: gateInfo.ReceiptPrinterName);

                await _parkingGateRepository.AddAsync(parkingGate, cancellationToken);
            }

            return Result.Ok();
        }

        private async Task<Result> UpdateExistingGatesAsync(
            IDictionary<Guid, ParkingGate> existingGateById,
            IEnumerable<GateInfo> gateInfos,
            GateType gateType,
            CancellationToken cancellationToken)
        {
            var gateInfoList = gateInfos
                .Where(g => g.GateId.HasValue)
                .ToList();

            var duplicateGateNumberInRequest = gateInfoList
                .GroupBy(g => g.GateNumber)
                .FirstOrDefault(g => g.Count() > 1);

            if (duplicateGateNumberInRequest is not null)
            {
                return Result.Fail(
                    new Error(
                        Code: "Gate.DuplicateGateNumberInRequest",
                        Message: string.Format(
                            ErrorMessage.Gate_DuplicateGateNumberInRequest,
                            duplicateGateNumberInRequest.Key,
                            gateType),
                        Type: ErrorType.Validation));
            }

            foreach (var gateInfo in gateInfoList)
            {
                if (!existingGateById.TryGetValue(gateInfo.GateId!.Value, out var gate))
                {
                    return Result.Fail(
                        new Error(
                            Code: "Gate.NotFound",
                            Message: string.Format(
                                ErrorMessage.Gate_NotFound,
                                gateInfo.GateId.Value),
                            Type: ErrorType.NotFound));
                }

                var validationResult = await ValidateGateInfoAsync(
                    gateInfo,
                    gateType,
                    cancellationToken);

                if (validationResult.IsFailure)
                {
                    return validationResult;
                }

                var duplicateGateNumberExists = await _parkingGateRepository.IsExistAsync(
                    g => g.Id != gate.Id &&
                         g.GateNumber == gateInfo.GateNumber &&
                         g.GateType == gateType,
                    cancellationToken);

                if (duplicateGateNumberExists)
                {
                    return Result.Fail(
                        new Error(
                            Code: "Gate.DuplicateGateNumberForType",
                            Message: string.Format(
                                ErrorMessage.Gate_DuplicateGateNumberForType,
                                gateInfo.GateNumber,
                                gateType),
                            Type: ErrorType.Conflict));
                }

                var onvifCameraSettingId = await CreateOrUpdateOnvifCameraSettingAsync(
                    gateInfo.ONVIFCameraSetting,
                    gate.ONVIFCameraSettingId,
                    cancellationToken);

                gate.UpdateGateInfo(
                    gateNumber: gateInfo.GateNumber,
                    gateType: gateType,
                    lprIp: gateInfo.LprIp,
                    pcIp: gateInfo.PcIp,
                    controlIp: gateInfo.ControlIp,
                    onvifCameraSettingId: onvifCameraSettingId,
                    isAssigned: gateInfo.IsAssigned,
                    assignedTo: gateInfo.IsAssigned ? gateInfo.AssignedTo : null,
                    hasScanner: gateInfo.HasScanner!.Value,
                    hasQrPrinterName: gateInfo.HasQrPrinterName,
                    qrPrinterName: gateInfo.QrPrinterName,
                    hasReceiptPrinterName: gateInfo.HasReceiptPrinterName,
                    receiptPrinterName: gateInfo.ReceiptPrinterName);
            }

            return Result.Ok();
        }

        private async Task<Result> ValidateGateInfoAsync(
            GateInfo gateInfo,
            GateType gateType,
            CancellationToken cancellationToken)
        {
            if (!gateInfo.HasScanner.HasValue)
            {
                return Result.Fail(
                    new Error(
                        Code: "Gate.HasScanner.Required",
                        Message: ErrorMessage.Gate_HasScanner_Required,
                        Type: ErrorType.Validation));
            }

            if (string.IsNullOrWhiteSpace(gateInfo.ControlIp))
            {
                return Result.Fail(
                    new Error(
                        Code: "Gate.ControlIp.Required",
                        Message: string.Format(
                            ErrorMessage.Gate_ControlIp_Required,
                            gateInfo.GateNumber),
                        Type: ErrorType.Validation));
            }

            if (gateInfo.IsAssigned && gateInfo.AssignedTo is null)
            {
                return Result.Fail(
                    new Error(
                        Code: "Gate.AssignedTo.Required",
                        Message: string.Format(
                            ErrorMessage.Gate_AssignedTo_Required,
                            gateInfo.GateNumber),
                        Type: ErrorType.Validation));
            }

            if (gateInfo.AssignedTo.HasValue)
            {
                var user = await _userRepository.GetByIdAsync(
                    gateInfo.AssignedTo.Value,
                    cancellationToken);

                var expectedRoleId = gateType == GateType.Entrance
                    ? SystemRoles.EntranceCashierRoleId
                    : SystemRoles.ExitCashierRoleId;

                if (user is null || user.RoleId != expectedRoleId)
                {
                    return Result.Fail(
                        new Error(
                            Code: "Gate.AssignedToInvalidUser",
                            Message: string.Format(
                                ErrorMessage.Gate_AssignedToInvalidUser,
                                gateInfo.GateNumber),
                            Type: ErrorType.Validation));
                }
            }

            if (gateInfo.ONVIFCameraSetting is not null)
            {
                if (string.IsNullOrWhiteSpace(gateInfo.ONVIFCameraSetting.UrlRequest))
                {
                    return Result.Fail(
                        new Error(
                            Code: "Gate.ONVIF.UrlRequest.Required",
                            Message: string.Format(
                                ErrorMessage.Gate_ONVIF_UrlRequest_Required_ForGate,
                                gateInfo.GateNumber),
                            Type: ErrorType.Validation));
                }

                if (string.IsNullOrWhiteSpace(gateInfo.ONVIFCameraSetting.UserName))
                {
                    return Result.Fail(
                        new Error(
                            Code: "Gate.ONVIF.UserName.Required",
                            Message: string.Format(
                                ErrorMessage.Gate_ONVIF_UserName_Required_ForGate,
                                gateInfo.GateNumber),
                            Type: ErrorType.Validation));
                }

                if (string.IsNullOrWhiteSpace(gateInfo.ONVIFCameraSetting.Password))
                {
                    return Result.Fail(
                        new Error(
                            Code: "Gate.ONVIF.Password.Required",
                            Message: string.Format(
                                ErrorMessage.Gate_ONVIF_Password_Required_ForGate,
                                gateInfo.GateNumber),
                            Type: ErrorType.Validation));
                }
            }

            if (gateInfo.HasQrPrinterName && string.IsNullOrWhiteSpace(gateInfo.QrPrinterName))
            {
                return Result.Fail(
                    new Error(
                        Code: "Gate.QrPrinterName.Required",
                        Message: ErrorMessage.Gate_QrPrinterName_RequiredWhenHasQrPrinterName,
                        Type: ErrorType.Validation));
            }

            if (gateInfo.HasReceiptPrinterName && string.IsNullOrWhiteSpace(gateInfo.ReceiptPrinterName))
            {
                return Result.Fail(
                    new Error(
                        Code: "Gate.ReceiptPrinterName.Required",
                        Message: ErrorMessage.Gate_ReceiptPrinterName_RequiredWhenHasReceiptPrinterName,
                        Type: ErrorType.Validation));
            }

            return Result.Ok();
        }

        private async Task<Guid?> CreateOrUpdateOnvifCameraSettingAsync(
            ONVIFCameraSettingDto? dto,
            Guid? existingCameraSettingId,
            CancellationToken cancellationToken)
        {
            if (dto is null)
            {
                return null;
            }

            if (existingCameraSettingId.HasValue)
            {
                var existing = await _onvifCameraSettingRepository.GetByIdAsync(
                    existingCameraSettingId.Value,
                    cancellationToken);

                if (existing is not null)
                {
                    existing.Update(
                        dto.UrlRequest,
                        dto.UserName,
                        dto.Password);

                    await _onvifCameraSettingRepository.SaveChangesAsync(cancellationToken);

                    return existing.Id;
                }
            }

            var cameraSetting = ONVIFCameraSetting.Create(
                dto.UrlRequest,
                dto.UserName,
                dto.Password);

            await _onvifCameraSettingRepository.AddAsync(cameraSetting, cancellationToken);
            await _onvifCameraSettingRepository.SaveChangesAsync(cancellationToken);

            return cameraSetting.Id;
        }

        private async Task SafeAuditAsync(
            string eventName,
            int statusCode,
            UpdateParkingConfigurationCommand request,
            int configurationId,
            CancellationToken cancellationToken)
        {
            try
            {
                await _auditLogger.LogAsync(
                    new AuditLogEntry(
                        EventName: eventName,
                        EventCategory: "ParkingSystem",
                        IsSuccess: true,
                        StatusCode: statusCode,
                        UserId: null,
                        GateId: null,
                        Extra: new
                        {
                            ConfigurationId = configurationId,
                            request.EntryGatesCount,
                            request.ExitGatesCount,
                            request.AllowedParkingSlots,
                            request.PriceType,
                            request.gracePeriodMinutes,
                            TotalEntryGates = request.EntryGates.Count,
                            TotalExitGates = request.ExitGates.Count,
                            EntryGatesWithScanner = request.EntryGates.Count(g => g.HasScanner == true),
                            ExitGatesWithScanner = request.ExitGates.Count(g => g.HasScanner == true),
                            LoggedAt = DateTime.UtcNow
                        }),
                    cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Audit logging failed for {EventName}. ConfigurationId: {ConfigurationId}",
                    eventName,
                    configurationId);
            }
        }
    }
}