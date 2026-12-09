using CoffeeStamp.Web.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CoffeeStamp.Web.Pages.Admin;

public class ReportsModel : PageModel
{
    /// <summary>ช่วงตั้งต้นให้ตรงกับ default ของ API คือย้อนหลัง 7 วันถึงวันนี้</summary>
    public DateOnly DefaultTo { get; private set; }
    public DateOnly DefaultFrom { get; private set; }

    public void OnGet()
    {
        DefaultTo = BangkokTime.Today();
        DefaultFrom = DefaultTo.AddDays(-6);
    }
}
