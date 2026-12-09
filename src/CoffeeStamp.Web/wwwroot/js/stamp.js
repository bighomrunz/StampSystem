// หน้าสแตมป์ — ทางหลักของช่วงที่เปิดใช้แค่การสแตมป์
// เลือกลูกค้า → จำนวนแก้ว → ช่องทางชำระ → กดสแตมป์ครั้งเดียวจบ
// ยอดแต้มทั้งหมดมาจากเซิร์ฟเวอร์ ฝั่งนี้ไม่คำนวณเอง
(function () {
    "use strict";

    const api = window.CoffeeStamp.api;
    const toast = window.CoffeeStamp.toast;

    const el = {
        chosen: document.getElementById("chosen"),
        chosenName: document.getElementById("chosen-name"),
        chosenSub: document.getElementById("chosen-sub"),
        change: document.getElementById("change-customer"),
        pickArea: document.getElementById("pick-area"),
        search: document.getElementById("cust-search"),
        results: document.getElementById("cust-results"),
        scan: document.getElementById("scan-qr"),
        amount: document.getElementById("amount"),
        payGrid: document.getElementById("pay-grid"),
        punchPreview: document.getElementById("punch-preview"),
        punchResult: document.getElementById("punch-result"),
        resultCard: document.getElementById("result-card"),
        resultName: document.getElementById("result-name"),
        resultNote: document.getElementById("result-note"),
        undo: document.getElementById("undo-stamp"),
        customerLink: document.getElementById("result-customer-link"),
        redeemCard: document.getElementById("redeem-card"),
        redeemSummary: document.getElementById("redeem-summary"),
        redeemOptions: document.getElementById("redeem-options")
    };

    let picked = null;       // { id, name, phoneDisplay, balance } หรือ { qrToken }
    let payment = "Cash";
    let lastResult = null;   // ผลสแตมป์ครั้งล่าสุด ใช้กับปุ่มยกเลิก
    let searchTimer = null;
    let previewCard = null;  // สภาพบัตรที่กำลังแสดงอยู่ ใช้คิดว่าแตะช่องไหนเท่ากับกี่แก้ว
    let stamping = false;    // กันนิ้วลั่นกดซ้ำระหว่างรอเซิร์ฟเวอร์

    function escapeHtml(text) {
        const div = document.createElement("div");
        div.textContent = text == null ? "" : String(text);
        return div.innerHTML;
    }

    // --- บัตรสะสมแต้ม: วาดให้เหมือนบัตรกระดาษที่ปั๊มด้วยมือ ---
    // พนักงานกวาดตาครั้งเดียวต้องรู้ว่าเหลืออีกกี่ช่อง ไม่ต้องอ่านตัวเลข

    const CUP_SVG =
        '<svg class="punch-cup" viewBox="0 0 32 32" aria-hidden="true" focusable="false">' +
        '<g fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round">' +
        '<path d="M12 3.2c-1 1.6-1 2.6 0 4.2M16 2.4c-1 1.8-1 2.8 0 4.6' +
        'M20 3.2c-1 1.6-1 2.6 0 4.2"/></g>' +
        '<path fill="currentColor" d="M6.5 11h15.5v5.2a7.75 7.75 0 0 1-15.5 0V11z"/>' +
        '<path fill="none" stroke="currentColor" stroke-width="2" ' +
        'd="M22.6 12.6h1.7a3.2 3.2 0 0 1 0 6.4h-1.7"/>' +
        '<rect x="4" y="24.6" width="24" height="3.2" rx="1.6" fill="currentColor"/>' +
        "</svg>";

    /// แปลงแต้มที่ใช้ได้เป็นสภาพของบัตรหนึ่งใบ
    /// rollOver = true สำหรับบัตรที่ใช้ปั๊ม บัตรเต็มพอดีให้ขึ้นใบใหม่ ไม่งั้นจะไม่เหลือช่องให้แตะ
    /// rollOver = false สำหรับบัตรในหน้าผลลัพธ์ ปั๊มช่องสุดท้ายแล้วต้องเห็นใบเต็ม ไม่ใช่ใบเปล่า
    function cardState(usableStamps, stampsPerReward, rollOver) {
        const total = Math.max(1, stampsPerReward || 10);
        const usable = Math.max(0, usableStamps || 0);
        const remainder = usable % total;
        const filled = remainder === 0 && usable > 0 && !rollOver ? total : remainder;

        return {
            total: total,
            usable: usable,
            filled: filled,
            rewards: Math.floor(usable / total),
            toNext: total - filled
        };
    }

    function punchCardHtml(state, freshCount, idle, tappableAhead) {
        const fresh = Math.max(0, Math.min(freshCount || 0, state.filled));
        const firstFresh = state.filled - fresh + 1;
        const lastTappable = state.filled + Math.max(0, tappableAhead || 0);
        let slots = "";

        for (let n = 1; n <= state.total; n++) {
            const isFree = n === state.total;
            const isFilled = n <= state.filled;
            const isTappable = !isFilled && n <= lastTappable;
            // เอียงทีละช่องไม่เท่ากัน ให้ดูเหมือนปั๊มมือ ไม่ใช่ตารางพิมพ์
            const tilt = ((n * 37) % 9) - 4;
            const classes = ["punch-slot"];

            if (isFree) { classes.push("punch-free"); }
            if (isFilled) { classes.push("punch-filled"); }
            if (isFilled && fresh > 0 && n >= firstFresh) { classes.push("punch-fresh"); }
            if (isTappable) { classes.push("punch-tap"); }
            if (n === state.filled + 1 && isTappable) { classes.push("punch-next"); }

            const inner = isFilled
                ? CUP_SVG
                : '<span class="punch-num">' + (isFree ? "ฟรี" : n) + "</span>";

            // ช่องที่แตะได้เป็นปุ่มจริง เพื่อให้กดด้วยนิ้วและด้วยคีย์บอร์ดได้เหมือนกัน
            slots += isTappable
                ? '<button type="button" class="' + classes.join(" ") + '" data-stamp="' + n +
                    '" style="--tilt:' + tilt + 'deg" title="ปั๊มถึงช่องที่ ' + n + '">' +
                    inner + "</button>"
                : '<div class="' + classes.join(" ") + '" style="--tilt:' + tilt + 'deg">' +
                    inner + "</div>";
        }

        const badge = !idle && state.rewards > 0
            ? '<span class="punch-badge">แลกฟรีได้ ' + state.rewards + " แก้ว</span>"
            : "";

        const foot = idle
            ? '<span class="punch-hint">เลือกลูกค้าก่อน แล้วแตะช่องบนบัตรเพื่อปั๊มได้เลย</span>'
            : "<span>มีอยู่ <strong>" + state.usable + "</strong> แต้ม</span><span>" +
                (state.toNext === 0
                    ? "ครบใบแล้ว แลกฟรีได้เลย"
                    : "อีก " + state.toNext + " แก้ว ได้ฟรี 1 แก้ว") + "</span>";

        return '<div class="punch-card' + (idle ? " punch-idle" : "") + '">' +
            '<div class="punch-head"><div>' +
            '<div class="punch-title">บัตรสะสมแต้ม</div>' +
            '<div class="punch-sub">ครบ ' + state.total + " ช่อง รับฟรี 1 แก้ว</div>" +
            "</div>" + badge + "</div>" +
            '<div class="punch-grid">' + slots + "</div>" +
            '<div class="punch-foot">' + foot + "</div>" +
            "</div>";
    }

    /// วาดบัตรลงในกล่องที่ระบุ ส่ง null = กลับไปเป็นบัตรเปล่า (ยังไม่เลือกลูกค้า)
    /// แตะได้เฉพาะบัตรใบที่กำลังจะปั๊ม และไม่เกินเพดานแต้มต่อออเดอร์ที่ร้านตั้งไว้
    function drawCard(box, state, freshCount) {
        if (!box) { return; }

        const idle = state === null;
        const shown = idle ? cardState(0, Number(box.dataset.total) || 10) : state;

        const tappable = box === el.punchPreview && !idle
            ? Number(box.dataset.max) || 6
            : 0;

        box.innerHTML = punchCardHtml(shown, freshCount, idle, tappable);
        box.hidden = false;

        if (box === el.punchPreview) { previewCard = idle ? null : shown; }
    }

    function showPicked(label, sub) {
        el.chosenName.textContent = label;
        el.chosenSub.textContent = sub || "";
        el.chosen.hidden = false;
        el.pickArea.hidden = true;
        loadRedeemOptions();
    }

    // แสดงปุ่มแลกรางวัลเฉพาะตอนที่ลูกค้ามีแต้มพอจริง ๆ
    // แต้มที่ใช้ได้นับจากฝั่งเซิร์ฟเวอร์ (ไม่รวมก้อนที่หมดอายุแล้ว)
    async function loadRedeemOptions() {
        el.redeemCard.hidden = true;
        if (!picked || !picked.id) { return; }

        try {
            const eligibility = await api.get("/api/rewards/eligibility/" + picked.id);
            drawCard(el.punchPreview,
                cardState(eligibility.usableStamps, eligibility.stampsPerReward, true));

            if (eligibility.rewardsAvailable < 1) {
                el.redeemSummary.textContent = "มี " + eligibility.usableStamps + " แต้ม · อีก " +
                    eligibility.stampsToNextReward + " แต้มแลกได้ 1 แก้ว";
                el.redeemOptions.innerHTML = "";
                el.redeemCard.hidden = false;
                return;
            }

            const rewards = await api.get("/api/rewards/options");
            const usable = rewards.items.filter(function (i) { return i.canRedeem; });

            el.redeemSummary.textContent = "แลกได้ " + eligibility.rewardsAvailable +
                " แก้ว (ใช้ " + rewards.stampsPerReward + " แต้มต่อแก้ว)";

            el.redeemOptions.innerHTML = '<div class="staff-list">' + usable.map(function (i) {
                const extra = i.topUpAmount > 0
                    ? ' <span class="text-muted">จ่ายเพิ่ม ' + money(i.topUpAmount) + " ฿</span>"
                    : "";
                return '<button type="button" class="btn btn-lg btn-outline" data-redeem="' +
                    i.menuItemId + '" data-topup="' + i.topUpAmount + '">' +
                    escapeHtml(i.name) + extra + "</button>";
            }).join("") + "</div>";

            el.redeemCard.hidden = false;
        } catch (err) {
            toast(err.message, "error");
        }
    }

    document.addEventListener("click", async function (event) {
        const button = event.target.closest("[data-redeem]");
        if (!button || !picked || !picked.id) { return; }

        const topUp = Number(button.dataset.topup || 0);
        const name = button.textContent.trim();
        const confirmText = topUp > 0
            ? "แลก " + name + " โดยเก็บเงินเพิ่ม " + money(topUp) + " บาท?"
            : "แลก " + name + " ฟรี?";

        if (!window.confirm(confirmText)) { return; }

        button.disabled = true;
        try {
            const result = await api.post("/api/rewards/redeem", {
                customerId: picked.id,
                menuItemId: Number(button.dataset.redeem),
                topUpPaymentMethod: payment
            });

            let message = "แลก " + result.menuName + " แล้ว ใช้ " + result.stampsUsed + " แต้ม";
            if (result.topUpAmount > 0) {
                message += " · เก็บเพิ่ม " + money(result.topUpAmount) + " ฿";
            }
            toast(message, "success");

            el.resultCard.hidden = false;
            el.resultName.textContent = result.customerName || "สมาชิก";
            drawCard(el.punchResult, cardState(result.balance, result.stampsPerReward));
            el.resultNote.textContent = "แลก " + result.menuName + " · ออเดอร์ " + result.orderNo;
            lastResult = null;

            await loadRedeemOptions();
        } catch (err) {
            toast(err.message, "error");
            button.disabled = false;
        }
    });

    function resetPick() {
        picked = null;
        el.chosen.hidden = true;
        el.pickArea.hidden = false;
        el.search.value = "";
        el.results.innerHTML = "";
        el.redeemCard.hidden = true;
        drawCard(el.punchPreview, null);
        el.search.focus();
    }

    async function search() {
        try {
            const rows = await api.get("/api/customers?q=" + encodeURIComponent(el.search.value));
            if (rows.length === 0) {
                el.results.innerHTML =
                    '<p class="text-muted">ไม่พบสมาชิก — กด "เพิ่มสมาชิกใหม่" ได้เลย</p>';
                return;
            }

            el.results.innerHTML = '<div class="staff-list">' + rows.map(function (c) {
                return '<button type="button" class="btn btn-lg btn-outline" ' +
                    'data-pick="' + c.id + '" ' +
                    'data-name="' + escapeHtml(c.name) + '" ' +
                    'data-phone="' + escapeHtml(c.phoneDisplay) + '" ' +
                    'data-balance="' + c.balance + '">' +
                    escapeHtml(c.name) + ' <span class="text-muted">' +
                    escapeHtml(c.phoneDisplay) + '</span> <span class="mono">' +
                    c.balance + ' แต้ม</span></button>';
            }).join("") + "</div>";
        } catch (err) {
            el.results.innerHTML = '<div class="alert alert-error">' +
                escapeHtml(err.message) + "</div>";
        }
    }

    el.search.addEventListener("input", function () {
        clearTimeout(searchTimer);
        searchTimer = setTimeout(search, 250);
    });

    el.results.addEventListener("click", function (event) {
        const button = event.target.closest("[data-pick]");
        if (!button) { return; }

        picked = { id: Number(button.dataset.pick), name: button.dataset.name };
        showPicked(button.dataset.name,
            button.dataset.phone + " · มีอยู่ " + button.dataset.balance + " แต้ม");
    });

    el.change.addEventListener("click", resetPick);

    el.scan.addEventListener("click", function () {
        if (!window.CoffeeStampScan) {
            toast("เบราว์เซอร์นี้สแกนไม่ได้ ใช้การค้นชื่อแทน", "error");
            return;
        }

        window.CoffeeStampScan.open({
            label: "สแกน QR จากหน้าบัตรของลูกค้า",
            onToken: async function (token) {
                try {
                    // อ่าน QR เพื่อยืนยันว่าเป็นใคร การอ่านไม่ทำให้ QR ใช้ไม่ได้
                    const summary = await api.post("/api/customers/resolve", { qrToken: token });
                    picked = { qrToken: token, name: summary.displayName };
                    showPicked(summary.displayName || "สมาชิก",
                        "จาก QR · มีอยู่ " + summary.balance + " แต้ม");
                    drawCard(el.punchPreview,
                        cardState(summary.balance, summary.stampsPerReward, true));
                } catch (err) {
                    toast(err.message, "error");
                }
            }
        });
    });

    el.payGrid.addEventListener("click", function (event) {
        const button = event.target.closest("[data-pay]");
        if (!button) { return; }

        payment = button.dataset.pay;
        Array.from(el.payGrid.children).forEach(function (b) {
            b.classList.toggle("pay-selected", b === button);
        });
    });

    async function doStamp(cupCount) {
        if (picked === null || stamping) { return; }

        stamping = true;
        el.punchPreview.classList.add("punch-busy");
        try {
            const body = {
                cups: cupCount,
                paymentMethod: payment,
                amount: el.amount.value === "" ? null : Number(el.amount.value)
            };
            if (picked.id) { body.customerId = picked.id; } else { body.qrToken = picked.qrToken; }

            const result = await api.post("/api/stamp", body);
            lastResult = result;

            el.resultCard.hidden = false;
            el.resultName.textContent = result.customerName || "สมาชิก";
            // ปั๊มช่องใหม่ให้เห็นตอนลงพอดี พนักงานจะรู้ว่าแต้มเข้าแล้วโดยไม่ต้องอ่านตัวเลข
            drawCard(el.punchResult,
                cardState(result.balance, result.stampsPerReward), result.earned);
            el.customerLink.href = "/Customers?focus=" + result.customerId;

            let note = "ได้รับ " + result.earned + " แต้ม · ออเดอร์ " + result.orderNo;
            if (result.rewardsAvailable > 0) {
                note += " · แลกฟรีได้ " + result.rewardsAvailable + " แก้ว";
            }
            if (result.expiresAt) { note += " · หมดอายุ " + result.expiresAt; }
            el.resultNote.textContent = note;

            toast("สแตมป์ " + result.earned + " แต้มแล้ว", "success");
            resetPick();
            el.amount.value = "";
            el.resultCard.scrollIntoView({ behavior: "smooth", block: "nearest" });
        } catch (err) {
            toast(err.message, "error");
        } finally {
            stamping = false;
            el.punchPreview.classList.remove("punch-busy");
        }
    }

    // แตะช่องบนบัตรได้เลยเหมือนปั๊มบัตรกระดาษ
    // แตะช่องที่ 9 ตอนมี 7 แต้ม = ปั๊มทีเดียว 2 แก้ว เป็นออเดอร์เดียว ไม่ใช่สองใบ
    el.punchPreview.addEventListener("click", function (event) {
        const slot = event.target.closest("[data-stamp]");

        if (!slot) {
            if (picked === null) { el.search.focus(); }
            return;
        }

        if (previewCard === null) { return; }
        doStamp(Number(slot.dataset.stamp) - previewCard.filled);
    });

    // สแตมป์ผิดแก้ได้ทันทีโดยไม่ต้องออกบัตรใหม่ — ลดแต้มพนักงานทำได้เอง
    el.undo.addEventListener("click", async function () {
        if (!lastResult) { return; }

        const reason = window.prompt("ยกเลิกสแตมป์ครั้งล่าสุด เหตุผล?", "สแตมป์ผิด");
        if (!reason) { return; }

        el.undo.disabled = true;
        try {
            const result = await api.post("/api/stamp/correct/" + lastResult.customerId, {
                delta: -lastResult.earned,
                reason: reason
            });

            drawCard(el.punchResult, cardState(result.balance, lastResult.stampsPerReward));
            el.resultNote.textContent = "ยกเลิกแล้ว " + lastResult.earned +
                " แต้ม · ยอดคงเหลือ " + result.balance;
            toast("ยกเลิกสแตมป์แล้ว", "success");
            lastResult = null;
        } catch (err) {
            toast(err.message, "error");
        } finally {
            el.undo.disabled = false;
        }
    });

    drawCard(el.punchPreview, null);
    el.search.focus();
})();
