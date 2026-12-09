using CoffeeStamp.Web.Services;

namespace CoffeeStamp.Web.Api;

public static class ReportEndpoints
{
    public static void MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        // รายงานเป็นข้อมูลทั้งร้าน จึงจำกัดไว้ที่ผู้จัดการขึ้นไป
        var group = app.MapGroup("/reports").RequireAuthorization("Manager");

        group.MapGet("/sales", async (string? from, string? to, ReportService reports,
            CancellationToken ct) =>
        {
            var (fromDate, toDate) = ParseRange(from, to);
            var report = await reports.GetSalesAsync(fromDate, toDate, ct);

            return Results.Ok(new
            {
                from = report.From.ToString("yyyy-MM-dd"),
                to = report.To.ToString("yyyy-MM-dd"),
                grossSales = report.GrossSales,
                paidOrders = report.PaidOrders,
                voidedOrders = report.VoidedOrders,
                voidedAmount = report.VoidedAmount,
                rewardCups = report.RewardCups,
                byMenu = report.ByMenu.Select(m => new
                {
                    name = m.Name,
                    quantity = m.Quantity,
                    total = m.Total,
                    rewardCups = m.RewardCups
                }),
                byHour = report.ByHour.Select(h => new
                {
                    hour = h.Hour,
                    label = $"{h.Hour:D2}:00",
                    orders = h.Orders,
                    total = h.Total
                }),
                byPayment = report.ByPayment.Select(p => new
                {
                    method = p.Method.ToString(),
                    label = PaymentLabel(p.Method),
                    orders = p.Orders,
                    total = p.Total
                }),
                stamps = new
                {
                    earned = report.Stamps.Earned,
                    redeemed = report.Stamps.Redeemed,
                    expired = report.Stamps.Expired,
                    adjusted = report.Stamps.Adjusted,
                    net = report.Stamps.Net
                },
                redemptions = report.Redemptions.Select(r => new
                {
                    menuName = r.MenuName,
                    source = r.Source.ToString(),
                    sourceLabel = r.Source == Domain.RedemptionSource.PaperCard
                        ? "บัตรกระดาษ"
                        : "แต้มในระบบ",
                    count = r.Count,
                    topUpTotal = r.TopUpTotal
                })
            });
        });

        group.MapGet("/anomalies", async (string? from, string? to, ReportService reports,
            CancellationToken ct) =>
        {
            var (fromDate, toDate) = ParseRange(from, to);
            var anomalies = await reports.GetAnomaliesAsync(fromDate, toDate, ct);

            return Results.Ok(new
            {
                from = fromDate.ToString("yyyy-MM-dd"),
                to = toDate.ToString("yyyy-MM-dd"),
                count = anomalies.Count,
                items = anomalies.Select(a => new
                {
                    level = a.Level.ToString(),
                    kind = a.Kind,
                    title = a.Title,
                    detail = a.Detail,
                    staffName = a.StaffName,
                    businessDate = a.BusinessDate?.ToString("dd/MM/yyyy")
                })
            });
        });
    }

    /// <summary>ไม่ส่งช่วงมา = ย้อนหลัง 7 วันถึงวันนี้ ซึ่งเป็นช่วงที่เจ้าของร้านดูบ่อยสุด</summary>
    private static (DateOnly From, DateOnly To) ParseRange(string? from, string? to)
    {
        var today = BangkokTime.Today();
        var toDate = DateOnly.TryParse(to, out var parsedTo) ? parsedTo : today;
        var fromDate = DateOnly.TryParse(from, out var parsedFrom)
            ? parsedFrom
            : toDate.AddDays(-6);

        return (fromDate, toDate);
    }

    private static string PaymentLabel(Domain.PaymentMethod method) => method switch
    {
        Domain.PaymentMethod.Cash => "เงินสด",
        Domain.PaymentMethod.PromptPay => "พร้อมเพย์",
        Domain.PaymentMethod.PaoTang => "เป๋าตัง",
        _ => method.ToString()
    };
}
