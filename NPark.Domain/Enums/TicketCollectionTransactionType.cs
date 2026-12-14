using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NPark.Domain.Enums
{
    public enum TicketCollectionTransactionType
    {
        EnterTickets = 1,
        ExceedTransactions = 2,
        ExitTickets = 3,
        ParkingBatch = 4
    }
}