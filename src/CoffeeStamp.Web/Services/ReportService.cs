using CoffeeStamp.Web.Data;
using CoffeeStamp.Web.Domain;
using Microsoft.EntityFrameworkCore;

namespace CoffeeStamp.Web.Services;

public record SalesByMenuRow(string Name, int Quantity, decimal Total, int RewardCups);

public record SalesByHourRow(int Hour, int Orders, decimal Total);

public record PaymentRow(PaymentMethod Method, int Orders, decimal Total);

public record StampMovement(int Earned, int Redeemed, int Expired, int Adjusted, int Net);

public record RedemptionRow(string MenuName, RedemptionSource Source, int Count, decimal TopUpTotal);

public record SalesReport(
    DateOnly From,
    DateOnly To,
    decimal GrossSales,
    int PaidOrders,
    int VoidedOrders,
    decimal VoidedAmount,
    int RewardCups,
    List<SalesByMenuRow> ByMenu,
    List<SalesByHourRow> ByHour,
    List<PaymentRow> ByPayment,
    StampMovement Stamps,
    List<RedemptionRow> Redemptions);

/// <summary>ระดับความสำคัญของสิ่งผิดปกติ ใช้จัดลำดับให้เจ้าของร้านดูตัวแดงก่อน</summary>
public enum AnomalyLevel
{
    Info = 1,
    Watch = 2,
    Alert = 3
}

public record Anomaly(
    AnomalyLevel Level,
    string Kind,
    string Title,
    string Detail,
    string? StaffName,
    DateOnly? BusinessDate);

/// <summary>
/// รายงานสำหรับเจ้าของร้าน (Phase 4)
///
/// ข้อมูลร้านเดียวสาขาเดียวต่อเดือนมีไม่กี่พันแถว จึงดึงช่วงที่เลือกมาแล้วสรุปในหน่วยความจำ
/// แทนการเขียน SQL รวมยอดที่ต้องแปลง time zone ใน query
/// ซึ่งอ่านยากและพลาดง่ายเรื่องวันทำการตามเวลาไทย
/// </summary>
public class ReportService
{
    /// <summary>ออกแต้มให้ลูกค้าคนเดิมโดยพนักงานคนเดิมเกินกี่ครั้งต่อวันถึงเรียกว่าผิดปกติ</summary>
    public const int SameCustomerEarnThreshold = 3;

    /// <summary>ยกเลิกออเดอร์กี่ครั้งในช่วงที่ดูถึงเรียกว่าผิดปกติ</summary>
    public const int VoidThreshold = 3;

    /// <summary>แก้แต้ม/ย้ายแต้ม/ขอข้ามเพดาน กี่ครั้งถึงเรียกว่าผิดปกติ</summary>
    public const int OverrideThreshold = 3;

    /// <summary>ผ่อนผันเวลาเปิดปิดร้านกี่นาที ก่อนจะนับว่าทำรายการนอกเวลา</summary>
    public const int OpeningHoursGraceMinutes = 30;

    private readonly AppDbContext _db;
    private readonly SettingsService _settings;

    public ReportService(AppDbContext db, SettingsService settings)
    {
        _db = db;
        _settings = settings;
    }

    /// <summary>
    /// รวมการเคลื่อนไหวแต้มในช่วงที่ดู แยกช่องให้เจ้าของร้านอ่านง่าย
    /// ledger เก็บการใช้แต้มเป็นจำนวนลบ จึงกลับเครื่องหมายเฉพาะช่องที่อ่านว่า "ใช้ไป/หมดอายุ"
    /// ส่วนช่องปรับแก้คงเครื่องหมายไว้ เพราะเป็นได้ทั้งเพิ่มและลด
    /// </summary>
    public static StampMovement SummarizeStamps(
        IEnumerable<(StampTransactionType Type, int Quantity)> rows)
    {
        var list = rows.ToList();

        int SumOf(StampTransactionType type) =>
            list.Where(m => m.Type == type).Sum(m => m.Quantity);

        return new StampMovement(
            SumOf(StampTransactionType.Earn),
            Math.Abs(SumOf(StampTransactionType.Redeem)),
            Math.Abs(SumOf(StampTransactionType.Expire)),
            SumOf(StampTransactionType.Adjust) + SumOf(StampTransactionType.Void),
            list.Sum(m => m.Quantity));
    }

    /// <summary>
    /// นอกเวลาเปิดร้านหรือไม่ คิดตามเวลาไทยและเผื่อเวลาเตรียมร้าน/เก็บร้าน
    /// OpeningHoursGraceMinutes นาที เพื่อไม่ให้ขึ้นเตือนทุกวันจากการเปิดเครื่องก่อนเวลา
    /// </summary>
    public static bool IsOutsideOpeningHours(DateTime createdAtUtc, TimeOnly open, TimeOnly close)
    {
        var grace = TimeSpan.FromMinutes(OpeningHoursGraceMinutes);
        var localTime = BangkokTime.ToLocal(createdAtUtc).TimeOfDay;

        return localTime < open.ToTimeSpan() - grace || localTime > close.ToTimeSpan() + grace;
    }

    public async Task<SalesReport> GetSalesAsync(DateOnly from, DateOnly to,
        CancellationToken ct = default)
    {
        if (to < from) (from, to) = (to, from);

        var orders = await _db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.BusinessDate >= from && o.BusinessDate <= to)
            .ToListAsync(ct);

        var paid = orders.Where(o => o.Status == OrderStatus.Paid).ToList();
        var voided = orders.Where(o => o.Status == OrderStatus.Voided).ToList();

        var byMenu = paid
            .SelectMany(o => o.Items)
            .GroupBy(i => i.NameSnapshot)
            .Select(g => new SalesByMenuRow(
                g.Key,
                g.Sum(i => i.Quantity),
                Money.Round(g.Sum(i => i.LineTotal)),
                g.Count(i => i.IsReward)))
            .OrderByDescending(r => r.Quantity)
            .ToList();

        // ชั่วโมงตามเวลาไทย ไม่ใช่ UTC ไม่งั้นกราฟจะเลื่อนไป 7 ชั่วโมง
        var byHour = paid
            .GroupBy(o => BangkokTime.ToLocal(o.CreatedAt).Hour)
            .Select(g => new SalesByHourRow(g.Key, g.Count(), Money.Round(g.Sum(o => o.Total))))
            .OrderBy(r => r.Hour)
            .ToList();

        var byPayment = paid
            .GroupBy(o => o.PaymentMethod)
            .Select(g => new PaymentRow(g.Key, g.Count(), Money.Round(g.Sum(o => o.Total))))
            .OrderByDescending(r => r.Total)
            .ToList();

        var fromUtc = BangkokTime.StartOfLocalDayUtc(from);
        var toUtc = BangkokTime.EndOfLocalDayUtc(to);

        var movements = await _db.StampTransactions.AsNoTracking()
            .Where(t => t.CreatedAt >= fromUtc && t.CreatedAt <= toUtc)
            .Select(t => new { t.Type, t.Quantity })
            .ToListAsync(ct);

        var stamps = SummarizeStamps(movements.Select(m => (m.Type, m.Quantity)));

        var redemptions = await _db.Redemptions.AsNoTracking()
            .Where(r => r.Order!.BusinessDate >= from && r.Order.BusinessDate <= to)
            .Select(r => new { r.MenuNameSnapshot, r.Source, r.TopUpAmount })
            .ToListAsync(ct);

        var redemptionRows = redemptions
            .GroupBy(r => new { r.MenuNameSnapshot, r.Source })
            .Select(g => new RedemptionRow(
                g.Key.MenuNameSnapshot,
                g.Key.Source,
                g.Count(),
                Money.Round(g.Sum(r => r.TopUpAmount))))
            .OrderByDescending(r => r.Count)
            .ToList();

        return new SalesReport(
            from,
            to,
            Money.Round(paid.Sum(o => o.Total)),
            paid.Count,
            voided.Count,
            Money.Round(voided.Sum(o => o.Total)),
            paid.SelectMany(o => o.Items).Count(i => i.IsReward),
            byMenu,
            byHour,
            byPayment,
            stamps,
            redemptionRows);
    }

    /// <summary>
    /// สิ่งผิดปกติตามที่ README ระบุ บวกสัญญาณที่เกิดจากโหมดคีย์มือ
    /// ทุกข้อเป็นแค่ "ควรไปดู" ไม่ใช่ข้อกล่าวหา จึงแสดงพร้อมตัวเลขให้เจ้าของร้านตัดสินเอง
    /// </summary>
    public async Task<List<Anomaly>> GetAnomaliesAsync(DateOnly from, DateOnly to,
        CancellationToken ct = default)
    {
        if (to < from) (from, to) = (to, from);

        var settings = await _settings.GetAsync(ct);
        var result = new List<Anomaly>();

        var staffNames = await _db.Staff.AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.Name, ct);

        string NameOf(int? id) =>
            id is not null && staffNames.TryGetValue(id.Value, out var name) ? name : "ไม่ทราบ";

        // 1. พนักงานคนเดียวออกแต้มให้ลูกค้าคนเดิมถี่ผิดปกติในหนึ่งวันทำการ
        var earns = await _db.StampTransactions.AsNoTracking()
            .Where(t => t.Type == StampTransactionType.Earn &&
                        t.Order!.BusinessDate >= from && t.Order.BusinessDate <= to)
            .Select(t => new
            {
                t.StaffId,
                t.CustomerId,
                BusinessDate = t.Order!.BusinessDate,
                CustomerName = t.Customer!.DisplayName,
                t.Quantity
            })
            .ToListAsync(ct);

        foreach (var g in earns
                     .GroupBy(e => new { e.StaffId, e.CustomerId, e.BusinessDate })
                     .Where(g => g.Count() >= SameCustomerEarnThreshold))
        {
            result.Add(new Anomaly(
                AnomalyLevel.Alert,
                "same_customer_repeat",
                "ออกแต้มให้ลูกค้าคนเดิมหลายครั้งในวันเดียว",
                $"{g.Count()} ครั้ง รวม {g.Sum(x => x.Quantity)} แต้ม " +
                $"ให้ {g.First().CustomerName ?? "สมาชิก"}",
                NameOf(g.Key.StaffId),
                g.Key.BusinessDate));
        }

        // 2. รายการนอกเวลาเปิดร้าน
        var ordersInRange = await _db.Orders.AsNoTracking()
            .Where(o => o.BusinessDate >= from && o.BusinessDate <= to &&
                        o.Status != OrderStatus.Cancelled)
            .Select(o => new { o.OrderNo, o.CreatedAt, o.StaffId, o.BusinessDate, o.Total })
            .ToListAsync(ct);

        foreach (var o in ordersInRange)
        {
            if (!IsOutsideOpeningHours(o.CreatedAt, settings.OpenTime, settings.CloseTime))
                continue;

            result.Add(new Anomaly(
                AnomalyLevel.Watch,
                "outside_hours",
                "ทำรายการนอกเวลาเปิดร้าน",
                $"ออเดอร์ {o.OrderNo} เวลา {BangkokTime.FormatTime(o.CreatedAt)} " +
                $"(ร้านเปิด {settings.OpenTime:HH\\:mm}-{settings.CloseTime:HH\\:mm})",
                NameOf(o.StaffId),
                o.BusinessDate));
        }

        // 3. ยกเลิกออเดอร์บ่อย
        var voids = await _db.Orders.AsNoTracking()
            .Where(o => o.BusinessDate >= from && o.BusinessDate <= to &&
                        o.Status == OrderStatus.Voided)
            .Select(o => new { o.VoidedByStaffId, o.Total })
            .ToListAsync(ct);

        foreach (var g in voids
                     .GroupBy(v => v.VoidedByStaffId)
                     .Where(g => g.Count() >= VoidThreshold))
        {
            result.Add(new Anomaly(
                AnomalyLevel.Alert,
                "frequent_void",
                "ยกเลิกออเดอร์บ่อย",
                $"{g.Count()} ครั้ง รวม {Money.Format(g.Sum(v => v.Total))} บาท",
                NameOf(g.Key),
                null));
        }

        // 4. ส่วนต่างตอนปิดยอดเกินเกณฑ์ที่ตั้งไว้
        var closes = await _db.DailyCloses.AsNoTracking()
            .Where(d => d.BusinessDate >= from && d.BusinessDate <= to)
            .Select(d => new { d.BusinessDate, d.VarianceTotal, d.ClosedByStaffId })
            .ToListAsync(ct);

        foreach (var c in closes.Where(c =>
                     Math.Abs(c.VarianceTotal) > settings.VarianceAlertThreshold))
        {
            result.Add(new Anomaly(
                AnomalyLevel.Alert,
                "close_variance",
                "ส่วนต่างตอนปิดยอดเกินเกณฑ์",
                $"ส่วนต่าง {Money.Format(c.VarianceTotal)} บาท " +
                $"(เกณฑ์ {Money.Format(settings.VarianceAlertThreshold)} บาท)",
                NameOf(c.ClosedByStaffId),
                c.BusinessDate));
        }

        // 5. การแก้แต้ม ย้ายแต้ม และขอข้ามเพดาน ซึ่งเป็นช่องทางที่สร้างแต้มได้โดยไม่ผ่านการขาย
        var fromUtc = BangkokTime.StartOfLocalDayUtc(from);
        var toUtc = BangkokTime.EndOfLocalDayUtc(to);
        var watchedActions = new[] { "stamp.correct", "stamp.transfer", "stamp.cap_override" };

        var overrides = await _db.AuditLogs.AsNoTracking()
            .Where(a => a.CreatedAt >= fromUtc && a.CreatedAt <= toUtc &&
                        watchedActions.Contains(a.Action))
            .Select(a => new { a.StaffId, a.Action })
            .ToListAsync(ct);

        foreach (var g in overrides
                     .GroupBy(a => a.StaffId)
                     .Where(g => g.Count() >= OverrideThreshold))
        {
            var breakdown = string.Join(", ", g.GroupBy(x => x.Action)
                .Select(x => $"{Describe(x.Key)} {x.Count()} ครั้ง"));

            result.Add(new Anomaly(
                AnomalyLevel.Watch,
                "manual_adjust",
                "แก้แต้มด้วยมือบ่อย",
                breakdown,
                NameOf(g.Key),
                null));
        }

        // 6. PIN ผู้จัดการหรือเจ้าของร้านถูกกรอกผิด อาจมีคนพยายามเดา
        var failedPins = await _db.AuditLogs.AsNoTracking()
            .Where(a => a.CreatedAt >= fromUtc && a.CreatedAt <= toUtc &&
                        (a.Action == "staff.manager_pin_failed" ||
                         a.Action == "staff.owner_pin_failed"))
            .CountAsync(ct);

        if (failedPins >= OverrideThreshold)
        {
            result.Add(new Anomaly(
                AnomalyLevel.Watch,
                "pin_failures",
                "กรอก PIN ผู้อนุมัติผิดหลายครั้ง",
                $"{failedPins} ครั้งในช่วงที่เลือก",
                null,
                null));
        }

        return result
            .OrderByDescending(a => a.Level)
            .ThenBy(a => a.BusinessDate)
            .ToList();
    }

    private static string Describe(string action) => action switch
    {
        "stamp.correct" => "แก้แต้ม",
        "stamp.transfer" => "ย้ายแต้ม",
        "stamp.cap_override" => "ข้ามเพดานแต้ม",
        _ => action
    };
}
