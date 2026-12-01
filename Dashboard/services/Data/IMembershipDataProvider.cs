using IT.WebServices.Dashboard.Services.Membership;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace IT.WebServices.Dashboard.Services.Data
{
    public sealed class PaymentRow
    {
        public string PaymentId { get; init; }
        public string SubscriptionId { get; init; }
        public int Status { get; init; }                // PaymentStatus
        public long AmountCents { get; init; }
        public long TaxCents { get; init; }
        public long TotalCents { get; init; }
        public DateTime? CreatedOnUTC { get; init; }
        public DateTime? PaidOnUTC { get; init; }
        public DateTime? PaidThruUTC { get; init; }
    }

    public interface IMembershipDataProvider
    {
        // Cached for a short time; rebuilt from SQL when stale
        Task<MembershipLedger> GetLedger();

        // Completed subscription payments in [start, end), optionally for one tier
        Task<long> GetRevenueCents(MembershipLedger ledger, DateTime start, DateTime end, string planId);

        Task<List<PaymentRow>> GetPaymentsForUser(string userId, IEnumerable<string> subscriptionIds);
    }
}
