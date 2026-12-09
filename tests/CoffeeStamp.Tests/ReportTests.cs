using CoffeeStamp.Web.Domain;
using CoffeeStamp.Web.Services;

namespace CoffeeStamp.Tests;

/// <summary>
/// รายงาน Phase 4 — ส่วนที่คิดเลขเองโดยไม่ต้องมีฐานข้อมูล
/// จุดที่พลาดง่ายคือเครื่องหมายของแต้ม และการแปลงเวลา UTC เป็นเวลาไทย
/// </summary>
public class StampMovementTests
{
    private static (StampTransactionType, int) Row(StampTransactionType type, int quantity) =>
        (type, quantity);

    [Fact]
    public void RedeemAndExpireAreShownAsPositiveAmountsUsed()
    {
        // ledger เก็บการใช้แต้มเป็นลบ แต่ช่อง "ใช้ไป" ในรายงานต้องอ่านเป็นจำนวนบวก
        var movement = ReportService.SummarizeStamps(new[]
        {
            Row(StampTransactionType.Earn, 10),
            Row(StampTransactionType.Redeem, -10),
            Row(StampTransactionType.Expire, -3)
        });

        Assert.Equal(10, movement.Earned);
        Assert.Equal(10, movement.Redeemed);
        Assert.Equal(3, movement.Expired);
    }

    [Fact]
    public void AdjustKeepsItsSignBecauseItGoesBothWays()
    {
        var movement = ReportService.SummarizeStamps(new[]
        {
            Row(StampTransactionType.Adjust, 5),
            Row(StampTransactionType.Adjust, -2)
        });

        Assert.Equal(3, movement.Adjusted);
    }

    [Fact]
    public void VoidCountsTowardsAdjustedBecauseBothAreCorrections()
    {
        var movement = ReportService.SummarizeStamps(new[]
        {
            Row(StampTransactionType.Adjust, 1),
            Row(StampTransactionType.Void, -2)
        });

        Assert.Equal(-1, movement.Adjusted);
    }

    [Fact]
    public void NetIsTheLedgerSumSoItMatchesTheCustomerBalance()
    {
        // ยอดสุทธิในรายงานต้องเท่ากับผลรวม ledger ตรง ๆ
        // ไม่ใช่ Earned - Redeemed - Expired + Adjusted ที่กลับเครื่องหมายไปแล้ว
        var rows = new[]
        {
            Row(StampTransactionType.Earn, 12),
            Row(StampTransactionType.Redeem, -10),
            Row(StampTransactionType.Expire, -1),
            Row(StampTransactionType.Adjust, -2),
            Row(StampTransactionType.Void, -1)
        };

        var movement = ReportService.SummarizeStamps(rows);

        Assert.Equal(rows.Sum(r => r.Item2), movement.Net);
        Assert.Equal(-2, movement.Net);
    }

    [Fact]
    public void EmptyRangeIsAllZeroNotAnError()
    {
        var movement = ReportService.SummarizeStamps([]);

        Assert.Equal(0, movement.Earned);
        Assert.Equal(0, movement.Redeemed);
        Assert.Equal(0, movement.Expired);
        Assert.Equal(0, movement.Adjusted);
        Assert.Equal(0, movement.Net);
    }
}

public class OpeningHoursAnomalyTests
{
    private static readonly TimeOnly Open = new(7, 0);
    private static readonly TimeOnly Close = new(18, 0);

    /// <summary>แปลงเวลาไทยเป็น UTC แบบที่ฐานข้อมูลเก็บ (ไทยเร็วกว่า UTC 7 ชั่วโมง)</summary>
    private static DateTime AtBangkok(int hour, int minute = 0) =>
        DateTime.SpecifyKind(
            new DateTime(2026, 3, 15, hour, minute, 0).AddHours(-7), DateTimeKind.Utc);

    [Theory]
    [InlineData(12, 0, false)]  // กลางวัน ปกติ
    [InlineData(7, 0, false)]   // เปิดร้านพอดี
    [InlineData(18, 0, false)]  // ปิดร้านพอดี
    [InlineData(6, 31, false)]  // เตรียมร้านก่อนเปิด อยู่ในช่วงผ่อนผัน
    [InlineData(18, 29, false)] // เก็บร้านหลังปิด อยู่ในช่วงผ่อนผัน
    [InlineData(6, 29, true)]   // ก่อนเวลาผ่อนผัน
    [InlineData(18, 31, true)]  // เลยเวลาผ่อนผัน
    [InlineData(2, 0, true)]    // กลางดึก
    public void GraceWindowIsHalfAnHourOnEachSide(int hour, int minute, bool expected)
    {
        Assert.Equal(expected, ReportService.IsOutsideOpeningHours(
            AtBangkok(hour, minute), Open, Close));
    }

    [Fact]
    public void HoursAreJudgedInBangkokTimeNotUtc()
    {
        // 05:00 UTC = เที่ยงวันในไทย ถ้าเทียบเป็น UTC ตรง ๆ จะถูกแจ้งผิดว่าทำรายการกลางดึก
        var noonBangkok = new DateTime(2026, 3, 15, 5, 0, 0, DateTimeKind.Utc);

        Assert.False(ReportService.IsOutsideOpeningHours(noonBangkok, Open, Close));
        Assert.Equal(12, BangkokTime.ToLocal(noonBangkok).Hour);
    }

    [Fact]
    public void GraceIsThirtyMinutes()
    {
        // ค่าคงที่นี้ผูกกับ test ด้านบน ถ้าแก้ต้องแก้ตารางด้วย
        Assert.Equal(30, ReportService.OpeningHoursGraceMinutes);
    }
}

public class ReportRangeTests
{
    [Fact]
    public void StartOfDayIsSevenHoursBeforeUtcMidnightOfTheSameDate()
    {
        // ขอบล่างของช่วงรายงานต้องเป็นเที่ยงคืนเวลาไทย = 17:00 UTC ของวันก่อนหน้า
        var startUtc = BangkokTime.StartOfLocalDayUtc(new DateOnly(2026, 3, 15));

        Assert.Equal(new DateTime(2026, 3, 14, 17, 0, 0, DateTimeKind.Utc), startUtc);
        Assert.Equal(new DateOnly(2026, 3, 15), BangkokTime.BusinessDate(startUtc));
    }

    [Fact]
    public void RangeCoversEveryMomentOfBothEndDays()
    {
        var day = new DateOnly(2026, 3, 15);
        var start = BangkokTime.StartOfLocalDayUtc(day);
        var end = BangkokTime.EndOfLocalDayUtc(day);

        Assert.True(start < end);
        Assert.Equal(day, BangkokTime.BusinessDate(start));
        Assert.Equal(day, BangkokTime.BusinessDate(end));
        Assert.True(end - start > TimeSpan.FromHours(23));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public void ThresholdsAreAtLeastThreeSoOneMistakeIsNotAnAccusation(int occurrences)
    {
        // ทำผิดครั้งเดียวไม่ควรขึ้นรายงาน เกณฑ์จึงเริ่มที่ 3
        Assert.True(occurrences >= ReportService.SameCustomerEarnThreshold);
        Assert.True(ReportService.SameCustomerEarnThreshold >= 3);
        Assert.True(ReportService.VoidThreshold >= 3);
        Assert.True(ReportService.OverrideThreshold >= 3);
    }

    [Fact]
    public void AlertSortsAboveWatchAndInfo()
    {
        // รายงานเรียงจาก Level มากไปน้อย ตัวที่ต้องตรวจจริงจึงต้องมีค่ามากที่สุด
        Assert.True(AnomalyLevel.Alert > AnomalyLevel.Watch);
        Assert.True(AnomalyLevel.Watch > AnomalyLevel.Info);
    }
}
