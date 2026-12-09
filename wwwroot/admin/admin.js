/* ConnectGuru admin dashboard — small, dependency-free behaviours (+ Chart.js when a page has charts). */
(function () {
  "use strict";
  var root = document.documentElement;

  // ── theme ──────────────────────────────────────────────────────────────
  function storedTheme() { try { return localStorage.getItem("cg-theme"); } catch (e) { return null; } }
  function setTheme(t) {
    if (t) root.setAttribute("data-theme", t); else root.removeAttribute("data-theme");
    try { t ? localStorage.setItem("cg-theme", t) : localStorage.removeItem("cg-theme"); } catch (e) { /* private mode */ }
    document.dispatchEvent(new CustomEvent("cg:theme"));
  }
  function isDark() {
    var t = root.getAttribute("data-theme");
    return t ? t === "dark" : window.matchMedia("(prefers-color-scheme: dark)").matches;
  }
  document.querySelectorAll("[data-theme-toggle]").forEach(function (b) {
    b.addEventListener("click", function () { setTheme(isDark() ? "light" : "dark"); });
  });

  // ── mobile nav ─────────────────────────────────────────────────────────
  var shell = document.querySelector(".shell");
  document.querySelectorAll("[data-nav-toggle]").forEach(function (b) {
    b.addEventListener("click", function () { shell && shell.classList.toggle("nav-open"); });
  });
  if (shell) shell.addEventListener("click", function (e) {
    if (shell.classList.contains("nav-open") && e.target === shell) shell.classList.remove("nav-open");
  });
  document.addEventListener("keydown", function (e) {
    if (e.key === "Escape" && shell) shell.classList.remove("nav-open");
  });

  // ── ⌘K / Ctrl+K / "/" focuses search ──────────────────────────────────
  var search = document.querySelector(".search input");
  document.addEventListener("keydown", function (e) {
    var typing = /input|textarea|select/i.test((e.target || {}).tagName || "");
    if (search && ((e.key === "k" && (e.metaKey || e.ctrlKey)) || (e.key === "/" && !typing))) {
      e.preventDefault(); search.focus(); search.select();
    }
  });

  // ── tabs ───────────────────────────────────────────────────────────────
  document.querySelectorAll("[data-tabs]").forEach(function (group) {
    var key = "cg-tab:" + location.pathname;
    var buttons = group.querySelectorAll("[data-tab]");
    function show(name) {
      buttons.forEach(function (b) { b.classList.toggle("on", b.getAttribute("data-tab") === name); b.setAttribute("aria-selected", b.getAttribute("data-tab") === name); });
      document.querySelectorAll("[data-panel]").forEach(function (p) { p.classList.toggle("on", p.getAttribute("data-panel") === name); });
      try { sessionStorage.setItem(key, name); } catch (e) { /* ignore */ }
    }
    buttons.forEach(function (b) { b.addEventListener("click", function () { show(b.getAttribute("data-tab")); }); });
    var initial = (location.hash || "").replace("#", "");
    if (!initial) { try { initial = sessionStorage.getItem(key) || ""; } catch (e) { initial = ""; } }
    var exists = Array.prototype.some.call(buttons, function (b) { return b.getAttribute("data-tab") === initial; });
    show(exists ? initial : buttons[0] && buttons[0].getAttribute("data-tab"));
  });

  // ── clickable table rows ───────────────────────────────────────────────
  document.querySelectorAll("tr[data-href]").forEach(function (tr) {
    tr.addEventListener("click", function (e) {
      if (e.target.closest("a, button, form, input, select")) return;
      if (e.metaKey || e.ctrlKey) window.open(tr.getAttribute("data-href"), "_blank");
      else location.href = tr.getAttribute("data-href");
    });
  });

  // ── confirm before destructive submits ─────────────────────────────────
  document.querySelectorAll("form[data-confirm]").forEach(function (f) {
    f.addEventListener("submit", function (e) {
      if (!window.confirm(f.getAttribute("data-confirm"))) e.preventDefault();
    });
  });

  // ── dialogs ────────────────────────────────────────────────────────────
  document.querySelectorAll("[data-open]").forEach(function (b) {
    b.addEventListener("click", function () {
      var d = document.getElementById(b.getAttribute("data-open"));
      if (d && d.showModal) { d.showModal(); var i = d.querySelector("input, textarea"); if (i) i.focus(); }
    });
  });
  document.querySelectorAll("dialog [data-close]").forEach(function (b) {
    b.addEventListener("click", function () { b.closest("dialog").close(); });
  });
  document.querySelectorAll("dialog.modal").forEach(function (d) {
    d.addEventListener("click", function (e) { if (e.target === d) d.close(); });
  });

  // ── show / hide password ───────────────────────────────────────────────
  document.querySelectorAll("[data-reveal]").forEach(function (b) {
    b.addEventListener("click", function () {
      var i = document.getElementById(b.getAttribute("data-reveal"));
      if (!i) return;
      i.type = i.type === "password" ? "text" : "password";
      b.textContent = i.type === "password" ? "Show" : "Hide";
    });
  });

  // ── image picker preview ───────────────────────────────────────────────
  document.querySelectorAll(".file-drop input[type=file]").forEach(function (inp) {
    inp.addEventListener("change", function () {
      var f = inp.files && inp.files[0], box = inp.closest(".file-drop");
      if (!f || !box) return;
      var thumb = box.querySelector(".thumb"), name = box.querySelector("b");
      if (thumb) { thumb.style.backgroundImage = "url('" + URL.createObjectURL(f) + "')"; thumb.innerHTML = ""; }
      if (name) name.textContent = f.name;
      var big = f.size > 5 * 1024 * 1024, hint = box.querySelector("span");
      if (hint) { hint.textContent = big ? "Too big: max 5 MB" : Math.round(f.size / 1024) + " KB · ready to upload"; hint.style.color = big ? "var(--red)" : ""; }
    });
  });

  // ── filters auto-submit ────────────────────────────────────────────────
  document.querySelectorAll("form[data-autosubmit] select").forEach(function (s) {
    s.addEventListener("change", function () { s.form.submit(); });
  });

  // ── toast ──────────────────────────────────────────────────────────────
  var toast = document.querySelector(".toast");
  if (toast) {
    var close = function () { toast.style.transition = "opacity .3s, transform .3s"; toast.style.opacity = "0"; toast.style.transform = "translateY(10px)"; setTimeout(function () { toast.remove(); }, 320); };
    toast.querySelector("button") && toast.querySelector("button").addEventListener("click", close);
    setTimeout(close, 5200);
  }

  // ── charts ─────────────────────────────────────────────────────────────
  var dataEl = document.getElementById("chart-data");
  if (!dataEl || !window.Chart) return;
  var data;
  try { data = JSON.parse(dataEl.textContent); } catch (e) { return; }
  var charts = [];

  function css(name) { return getComputedStyle(root).getPropertyValue(name).trim(); }
  function money(v) { return "₹" + Number(v).toLocaleString("en-IN", { maximumFractionDigits: 0 }); }

  function build() {
    charts.forEach(function (c) { c.destroy(); });
    charts = [];
    var ink3 = css("--ink-3"), line = css("--line"), accent = css("--accent"), ink = css("--ink"),
        green = css("--green"), violet = css("--violet"), blue = css("--blue"), marigold = css("--marigold"),
        red = css("--red"), amber = css("--amber"), surface = css("--surface");
    Chart.defaults.font.family = css("--font") || "Inter Tight, sans-serif";
    Chart.defaults.font.size = 12;
    Chart.defaults.color = ink3;
    var tooltip = { backgroundColor: ink, titleColor: surface, bodyColor: surface, padding: 12, cornerRadius: 12, boxPadding: 6, usePointStyle: true };

    var pulse = document.getElementById("chart-pulse");
    if (pulse && data.daily) {
      var ctx = pulse.getContext("2d");
      var grad = ctx.createLinearGradient(0, 0, 0, 260);
      grad.addColorStop(0, accent + "55"); grad.addColorStop(1, accent + "00");
      charts.push(new Chart(pulse, {
        type: "line",
        data: {
          labels: data.daily.labels,
          datasets: (function (n) { return [
            { label: n[0], data: data.daily.demands, borderColor: accent, backgroundColor: grad, fill: true, tension: .35, cubicInterpolationMode: "monotone", borderWidth: 2.5, pointRadius: 0, pointHoverRadius: 5 },
            { label: n[1], data: data.daily.responses, borderColor: green, tension: .35, cubicInterpolationMode: "monotone", borderWidth: 2, pointRadius: 0, pointHoverRadius: 5 },
            { label: n[2], data: data.daily.signups, borderColor: blue, tension: .35, cubicInterpolationMode: "monotone", borderWidth: 2, pointRadius: 0, pointHoverRadius: 5, borderDash: [5, 4] },
            { label: n[3], data: data.daily.inquiries, borderColor: violet, tension: .35, cubicInterpolationMode: "monotone", borderWidth: 2, pointRadius: 0, pointHoverRadius: 5, borderDash: [2, 3] }
          ].filter(function (d) { return d.label; }); })(data.daily.names || ["Requirements", "Responses", "Sign-ups", "Inquiries"])
        },
        options: {
          maintainAspectRatio: false, interaction: { mode: "index", intersect: false },
          plugins: { legend: { display: false }, tooltip: tooltip },
          scales: {
            x: { grid: { display: false }, border: { display: false }, ticks: { maxTicksLimit: 8 } },
            y: { beginAtZero: true, grid: { color: line }, border: { display: false }, ticks: { precision: 0, maxTicksLimit: 5 } }
          }
        }
      }));
    }

    var rev = document.getElementById("chart-revenue");
    if (rev && data.revenue) {
      charts.push(new Chart(rev, {
        type: "bar",
        data: { labels: data.revenue.labels, datasets: [{ label: "Revenue", data: data.revenue.values, backgroundColor: function (c) { return c.dataIndex === data.revenue.values.length - 1 ? accent : marigold + "88"; }, borderRadius: 10, borderSkipped: false, maxBarThickness: 42 }] },
        options: {
          maintainAspectRatio: false,
          plugins: { legend: { display: false }, tooltip: Object.assign({}, tooltip, { callbacks: { label: function (c) { return " " + money(c.parsed.y); } } }) },
          scales: {
            x: { grid: { display: false }, border: { display: false } },
            y: { beginAtZero: true, grid: { color: line }, border: { display: false }, ticks: { maxTicksLimit: 5, callback: function (v) { return v >= 1000 ? "₹" + (v / 1000) + "K" : "₹" + v; } } }
          }
        }
      }));
    }

    var donut = document.getElementById("chart-status");
    if (donut && data.status) {
      var palette = { Approved: green, Pending: amber, Rejected: red, Suspended: violet };
      charts.push(new Chart(donut, {
        type: "doughnut",
        data: { labels: data.status.labels, datasets: [{ data: data.status.values, backgroundColor: data.status.labels.map(function (l) { return palette[l] || ink3; }), borderColor: surface, borderWidth: 3, hoverOffset: 4 }] },
        options: { maintainAspectRatio: false, cutout: "72%", plugins: { legend: { display: false }, tooltip: tooltip } }
      }));
    }

    var mix = document.getElementById("chart-plans");
    if (mix && data.plans) {
      var cols = [accent, marigold, ink3, green, violet, blue];
      charts.push(new Chart(mix, {
        type: "doughnut",
        data: { labels: data.plans.labels, datasets: [{ data: data.plans.values, backgroundColor: cols, borderColor: surface, borderWidth: 3 }] },
        options: { maintainAspectRatio: false, cutout: "70%", plugins: { legend: { display: false }, tooltip: tooltip } }
      }));
    }
  }

  build();
  document.addEventListener("cg:theme", build);
  window.matchMedia("(prefers-color-scheme: dark)").addEventListener("change", build);
})();
