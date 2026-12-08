using IT.WebServices.Fragments.Authorization;
using IT.WebServices.Helpers;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace IT.WebServices.Dashboard.Services.Helpers
{
    public sealed class TierInfo
    {
        public string PlanId { get; init; }
        public string PlanName { get; init; }
        public long AmountCents { get; init; }
    }

    // Maps a subscription amount to the configured subscription tier: the highest tier whose price
    // the amount meets (the same rule as SubscriptionLevel). Amounts below every tier map to "Other".
    public sealed class TierResolver
    {
        public const string OTHER_PLAN_ID = "other";
        public static readonly TierInfo Other = new() { PlanId = OTHER_PLAN_ID, PlanName = "Other", AmountCents = 0 };

        private readonly List<TierInfo> descending;

        public TierResolver(IEnumerable<SubscriptionTier> tiers)
        {
            descending = (tiers ?? Enumerable.Empty<SubscriptionTier>())
                .Where(t => t != null && t.AmountCents > 0)
                .GroupBy(t => (long)t.AmountCents)
                .Select(g => g.First())
                .Select(t => new TierInfo
                {
                    PlanId = t.AmountCents.ToString(CultureInfo.InvariantCulture),
                    PlanName = string.IsNullOrWhiteSpace(t.Name)
                        ? (t.AmountCents / 100.0).ToString("$0.00", CultureInfo.InvariantCulture)
                        : t.Name,
                    AmountCents = t.AmountCents,
                })
                .OrderByDescending(t => t.AmountCents)
                .ToList();
        }

        public static TierResolver FromSettings(SettingsHelper settings)
            => new(settings?.Public?.Subscription?.Tiers);

        // Configured tiers, cheapest first (does not include Other)
        public IReadOnlyList<TierInfo> Tiers => descending.AsEnumerable().Reverse().ToList();

        public TierInfo Resolve(long amountCents)
            => descending.FirstOrDefault(t => t.AmountCents <= amountCents) ?? Other;
    }
}
