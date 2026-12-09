// หน้ารายงานเจ้าของร้าน: ยอดขายรายเมนู/รายชั่วโมง การเคลื่อนไหวแต้ม และรายการผิดปกติ
(function () {
    "use strict";

    const api = window.CoffeeStamp.api;
    const money = window.CoffeeStamp.money;

    const el = {
        from: document.getElementById("from"),
        to: document.getElementById("to"),
        load: document.getElementById("load"),
        body: document.getElementById("report-body")
    };

    function escapeHtml(text) {
        const div = document.createElement("div");
        div.textContent = text == null ? "" : String(text);
        return div.innerHTML;
    }

    function pad(value) {
        return String(value).padStart(2, "0");
    }

    /// วันที่ในช่องกรอกเป็นวันทำการตามเวลาไทย ไม่ใช่ UTC จึงอ่านเวลาไทยของเครื่องตรง ๆ
    function todayLocal() {
        const now = new Date();
        return now.getFullYear() + "-" + pad(now.getMonth() + 1) + "-" + pad(now.getDate());
    }

    function shiftDays(iso, days) {
        const parts = iso.split("-");
        const date = new Date(Number(parts[0]), Number(parts[1]) - 1, Number(parts[2]));
        date.setDate(date.getDate() + days);
        return date.getFullYear() + "-" + pad(date.getMonth() + 1) + "-" + pad(date.getDate());
    }

    /// วันที่ในรายงานแสดงแบบไทย วัน/เดือน/ปี ไม่ใช่รูปแบบ ISO ที่หน้าร้านอ่านยาก
    function thaiDate(iso) {
        const parts = String(iso || "").split("-");
        return parts.length === 3 ? parts[2] + "/" + parts[1] + "/" + parts[0] : iso;
    }

    function stat(label, value, extraClass) {
        return '<div class="stat"><div class="label">' + escapeHtml(label) +
            '</div><div class="value' + (extraClass ? " " + extraClass : "") + '">' +
            escapeHtml(value) + "</div></div>";
    }

    function table(headers, rows) {
        if (rows.length === 0) {
            return '<p class="text-muted">ไม่มีข้อมูลในช่วงนี้</p>';
        }

        const head = headers.map(function (h) {
            return '<th' + (h.num ? ' class="num"' : "") + ">" + escapeHtml(h.text) + "</th>";
        }).join("");

        const bodyHtml = rows.map(function (cells) {
            return "<tr>" + cells.map(function (c) {
                return "<td" + (c.num ? ' class="num"' : "") + ">" + (c.html || escapeHtml(c.text)) +
                    "</td>";
            }).join("") + "</tr>";
        }).join("");

        return '<div class="table-wrap"><table><thead><tr>' + head +
            "</tr></thead><tbody>" + bodyHtml + "</tbody></table></div>";
    }

    /// แท่งกราฟทำด้วย div ไม่ดึงไลบรารีกราฟ เพราะหน้านี้ใช้บนแท็บเล็ตหน้าร้านที่เน็ตช้า
    function hourChart(rows) {
        if (rows.length === 0) {
            return '<p class="text-muted">ไม่มีออเดอร์ในช่วงนี้</p>';
        }

        const max = rows.reduce(function (acc, r) { return Math.max(acc, Number(r.total)); }, 0);

        return '<div class="hour-chart">' + rows.map(function (r) {
            const pct = max > 0 ? Math.round((Number(r.total) / max) * 100) : 0;
            return '<div class="hour-row">' +
                '<span class="hour-label mono">' + escapeHtml(r.label) + "</span>" +
                '<span class="hour-bar"><span class="hour-fill" style="width:' + pct +
                '%"></span></span>' +
                '<span class="hour-value mono">' + money(r.total) + " ฿ · " + r.orders +
                " บิล</span></div>";
        }).join("") + "</div>";
    }

    function anomalyBadge(level) {
        if (level === "Alert") { return '<span class="badge badge-void">ต้องตรวจ</span>'; }
        if (level === "Watch") { return '<span class="badge badge-pending">เฝ้าดู</span>'; }
        return '<span class="badge badge-cancelled">ข้อสังเกต</span>';
    }

    function renderAnomalies(data) {
        if (data.count === 0) {
            return '<div class="alert alert-ok">ไม่พบรายการผิดปกติในช่วงนี้</div>';
        }

        return '<ul class="plain-list">' + data.items.map(function (a) {
            const meta = [a.staffName, a.businessDate].filter(Boolean).map(escapeHtml).join(" · ");
            return "<li><span>" + anomalyBadge(a.level) + " <strong>" + escapeHtml(a.title) +
                "</strong><br><span class=\"text-muted\">" + escapeHtml(a.detail) +
                (meta ? " — " + meta : "") + "</span></span></li>";
        }).join("") + "</ul>";
    }

    function render(sales, anomalies) {
        const s = sales.stamps;

        const html = [
            '<div class="card-title">สรุปยอด ' + escapeHtml(thaiDate(sales.from)) + " ถึง " +
                escapeHtml(thaiDate(sales.to)) + "</div>",
            '<div class="summary-grid">',
            stat("ยอดขาย", money(sales.grossSales) + " ฿"),
            stat("บิลที่ชำระแล้ว", String(sales.paidOrders)),
            stat("ยกเลิก", sales.voidedOrders + " บิล · " + money(sales.voidedAmount) + " ฿",
                sales.voidedOrders > 0 ? "variance-neg" : ""),
            stat("แก้วแลกฟรี", String(sales.rewardCups)),
            "</div>",

            '<div class="card"><div class="card-title">แต้มในช่วงนี้</div>',
            '<div class="summary-grid">',
            stat("ออกแต้ม", "+" + s.earned),
            stat("ใช้แลก", "-" + s.redeemed),
            stat("หมดอายุ", "-" + s.expired),
            stat("ปรับแก้", (s.adjusted >= 0 ? "+" : "") + s.adjusted),
            stat("คงเหลือสุทธิ", (s.net >= 0 ? "+" : "") + s.net,
                s.net < 0 ? "variance-neg" : ""),
            "</div></div>",

            '<div class="card"><div class="card-title">ยอดขายรายเมนู</div>',
            table(
                [{ text: "เมนู" }, { text: "จำนวน", num: true }, { text: "ยอด", num: true },
                 { text: "แลกฟรี", num: true }],
                sales.byMenu.map(function (m) {
                    return [
                        { text: m.name },
                        { text: String(m.quantity), num: true },
                        { text: money(m.total), num: true },
                        { text: String(m.rewardCups), num: true }
                    ];
                })),
            "</div>",

            '<div class="card"><div class="card-title">ยอดขายรายชั่วโมง</div>',
            hourChart(sales.byHour),
            "</div>",

            '<div class="card"><div class="card-title">ช่องทางชำระเงิน</div>',
            table(
                [{ text: "ช่องทาง" }, { text: "บิล", num: true }, { text: "ยอด", num: true }],
                sales.byPayment.map(function (p) {
                    return [
                        { text: p.label },
                        { text: String(p.orders), num: true },
                        { text: money(p.total), num: true }
                    ];
                })),
            "</div>",

            '<div class="card"><div class="card-title">การแลกของรางวัล</div>',
            table(
                [{ text: "เมนู" }, { text: "ที่มา" }, { text: "ครั้ง", num: true },
                 { text: "ส่วนต่างที่เก็บเพิ่ม", num: true }],
                sales.redemptions.map(function (r) {
                    return [
                        { text: r.menuName },
                        { text: r.sourceLabel },
                        { text: String(r.count), num: true },
                        { text: money(r.topUpTotal), num: true }
                    ];
                })),
            "</div>",

            '<div class="card"><div class="card-title">รายการผิดปกติ (' + anomalies.count +
                ")</div>",
            renderAnomalies(anomalies),
            "</div>"
        ].join("");

        el.body.innerHTML = html;
    }

    async function load() {
        const query = "?from=" + encodeURIComponent(el.from.value) +
            "&to=" + encodeURIComponent(el.to.value);

        el.body.innerHTML = '<p class="text-muted">กำลังโหลด…</p>';
        el.load.disabled = true;

        try {
            // ขอพร้อมกันเพราะสองรายงานไม่พึ่งพากัน
            const [sales, anomalies] = await Promise.all([
                api.get("/api/reports/sales" + query),
                api.get("/api/reports/anomalies" + query)
            ]);
            render(sales, anomalies);
        } catch (err) {
            el.body.innerHTML = '<div class="alert alert-error">' +
                escapeHtml(err.message) + "</div>";
        } finally {
            el.load.disabled = false;
        }
    }

    el.load.addEventListener("click", load);

    document.querySelectorAll("[data-range]").forEach(function (button) {
        button.addEventListener("click", function () {
            const range = button.dataset.range;
            const today = todayLocal();

            if (range === "today") {
                el.from.value = today;
            } else if (range === "month") {
                el.from.value = today.slice(0, 8) + "01";
            } else {
                el.from.value = shiftDays(today, -(Number(range) - 1));
            }

            el.to.value = today;
            load();
        });
    });

    load();
})();
