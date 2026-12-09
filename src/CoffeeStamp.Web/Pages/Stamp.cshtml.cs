using CoffeeStamp.Web.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CoffeeStamp.Web.Pages;

public class StampModel : PageModel
{
    private readonly StaffContext _staff;
    private readonly SettingsService _settings;

    public StampModel(StaffContext staff, SettingsService settings)
    {
        _staff = staff;
        _settings = settings;
    }

    /// <summary>ไม่มี claim อุปกรณ์ = ล็อกอินมาในโหมดติดตั้ง ยังสแตมป์ไม่ได้</summary>
    public bool HasDevice => _staff.DeviceId is not null;

    public bool IsManager => _staff.IsManagerOrAbove;

    /// <summary>จำนวนช่องบนบัตร ใช้วาดบัตรเปล่าตั้งแต่เปิดหน้า ก่อนเลือกลูกค้า</summary>
    public int StampsPerReward { get; private set; } = 10;

    /// <summary>เพดานแต้มต่อออเดอร์ ใช้จำกัดว่าแตะบนบัตรได้ไกลสุดกี่ช่อง</summary>
    public int MaxStampsPerOrder { get; private set; } = 6;

    public async Task OnGetAsync(CancellationToken ct)
    {
        try
        {
            var shop = await _settings.GetAsync(ct);
            StampsPerReward = shop.StampsPerReward;
            MaxStampsPerOrder = shop.MaxStampsPerOrder;
        }
        catch (Exception)
        {
            // อ่านการตั้งค่าไม่ได้ก็ยังสแตมป์ได้ แค่บัตรเปล่าใช้ค่าตั้งต้นไปก่อน
        }
    }
}
