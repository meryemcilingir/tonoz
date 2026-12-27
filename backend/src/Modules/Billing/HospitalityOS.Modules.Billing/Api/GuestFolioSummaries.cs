using System.Globalization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.Modules.Billing.Contracts;
using HospitalityOS.Modules.Billing.Features.Folios;

namespace HospitalityOS.Modules.Billing.Api;

/// <summary><see cref="IGuestFolioSummaries"/>: Billing's own query through its dispatcher (its own read-only unit of work).</summary>
internal sealed class GuestFolioSummaries(IDispatcher dispatcher) : IGuestFolioSummaries
{
    public const int RecentLines = 5;

    public async Task<GuestFolioSummary?> GetAsync(Guid stayId, CancellationToken cancellationToken)
    {
        var folio = await dispatcher.QueryAsync(new GetStayFolio(stayId), cancellationToken);
        if (folio.IsFailure)
        {
            return null;
        }

        var bill = folio.Value;
        return new GuestFolioSummary(
            Amount(bill.Balance.Amount),
            Amount(bill.TotalCharges.Amount),
            Amount(bill.TotalPayments.Amount),
            bill.Balance.Currency,
            [.. bill.Lines.Reverse().Take(RecentLines).Select(line => new GuestFolioSummaryLine(line.Description, line.BusinessDate, line.LowersBalance ? -Amount(line.Amount.Amount) : Amount(line.Amount.Amount)))]);
    }

    private static decimal Amount(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
