const app = (() => {
  const state = {
    currentRoute: "home",
    user: api.getUser(),
    unreadCount: 0,
    browseFilters: { type: "", category: "All", status: "All", q: "" },
    uploadedImages: { lost: null, found: null },
    adminData: null,
    adminTab: "reports"
  };

  const VALID_ROUTES = [
    "home",
    "browse",
    "report-lost",
    "report-found",
    "ai-matcher",
    "student",
    "admin",
    "office"
  ];

  // ---------- Initialization ----------
  function init() {
    bindNavigation();
    bindForms();
    bindBrowseFilters();
    bindAdminControls();
    initDefaultDates();
    renderNavAuth();
    refreshSession();

    const hashRoute = (window.location.hash || "#home").replace("#", "");
    navigate(VALID_ROUTES.includes(hashRoute) ? hashRoute : "home", false);
  }

  function initDefaultDates() {
    const today = new Date().toISOString().split("T")[0];
    ["lost-date", "found-date"].forEach((id) => {
      const el = document.getElementById(id);
      if (el) {
        el.value = today;
        el.max = today;
      }
    });
  }

  async function refreshSession() {
    if (!api.getToken()) {
      state.user = null;
      state.unreadCount = 0;
      renderNavAuth();
      return;
    }
    try {
      const res = await api.request("/api/auth/me");
      state.user = res.user;
      state.unreadCount = res.unreadNotifications || 0;
      api.setSession(api.getToken(), res.user);
      renderNavAuth();
      prefillContactForms();
    } catch {
      api.clearSession();
      state.user = null;
      state.unreadCount = 0;
      renderNavAuth();
    }
  }

  // ---------- Navigation & Routing ----------
  function bindNavigation() {
    document.addEventListener("click", (e) => {
      const routeLink = e.target.closest("[data-route]");
      if (routeLink) {
        e.preventDefault();
        navigate(routeLink.dataset.route);
        return;
      }
      const navBtn = e.target.closest("[data-nav]");
      if (navBtn) {
        e.preventDefault();
        navigate(navBtn.dataset.nav);
      }
    });

    const mobileBtn = document.getElementById("mobile-menu-btn");
    const mainNav = document.getElementById("main-nav");
    if (mobileBtn && mainNav) {
      mobileBtn.addEventListener("click", () => {
        const open = mainNav.classList.toggle("open");
        mobileBtn.setAttribute("aria-expanded", String(open));
      });
    }

    window.addEventListener("hashchange", () => {
      const route = (window.location.hash || "#home").replace("#", "");
      if (VALID_ROUTES.includes(route)) {
        navigate(route, false);
      }
    });
  }

  function navigate(route, pushHash = true) {
    if (!VALID_ROUTES.includes(route)) route = "home";
    state.currentRoute = route;

    if (pushHash && window.location.hash !== "#" + route) {
      window.location.hash = route;
    }

    document.querySelectorAll(".view").forEach((v) => v.classList.add("hidden"));
    const target = document.getElementById("view-" + route);
    if (target) {
      target.classList.remove("hidden");
      target.classList.add("active");
    }

    document.querySelectorAll(".nav-link").forEach((a) => {
      a.classList.toggle("active", a.dataset.route === route);
    });

    const mainNav = document.getElementById("main-nav");
    if (mainNav) mainNav.classList.remove("open");

    window.scrollTo({ top: 0, behavior: "smooth" });

    // View lifecycle hooks
    if (route === "home") loadHomeData();
    if (route === "browse") loadBrowseReports();
    if (route === "report-lost" || route === "report-found") {
      updateReportAuthBanners();
      prefillContactForms();
    }
    if (route === "ai-matcher") aiPreview.runComparison();
    if (route === "student") loadStudentDashboard();
    if (route === "admin") loadAdminDashboard();
    if (route === "office") prefillContactForms();
  }

  // ---------- Auth UI ----------
  function renderNavAuth() {
    const area = document.getElementById("nav-auth-area");
    const adminLink = document.getElementById("nav-admin-link");
    const notifBadge = document.getElementById("nav-notif-badge");

    if (state.user) {
      const isAdmin = state.user.role === "admin";
      if (adminLink) adminLink.classList.toggle("hidden", !isAdmin);

      if (notifBadge) {
        notifBadge.textContent = state.unreadCount;
        notifBadge.classList.toggle("hidden", state.unreadCount <= 0);
      }

      area.innerHTML = `
        <div class="user-pill">
          <span>${api.esc(state.user.name.split(" ")[0])}</span>
          <span class="user-role-tag ${isAdmin ? "admin" : ""}">${isAdmin ? "Admin" : "Student"}</span>
        </div>
        <button class="btn btn-sm btn-secondary" onclick="app.logout()">Sign Out</button>
      `;
    } else {
      if (adminLink) adminLink.classList.add("hidden");
      if (notifBadge) notifBadge.classList.add("hidden");
      area.innerHTML = `
        <button class="btn btn-sm btn-primary" onclick="app.openAuthModal('login')">Sign In</button>
      `;
    }
  }

  function updateReportAuthBanners() {
    const loggedIn = !!state.user;
    const lb = document.getElementById("lost-auth-banner");
    const fb = document.getElementById("found-auth-banner");
    if (lb) lb.classList.toggle("hidden", loggedIn);
    if (fb) fb.classList.toggle("hidden", loggedIn);
  }

  function prefillContactForms(force = false) {
    const sets = state.user
      ? [
          ["lost-contact-name", state.user.name],
          ["lost-contact-email", state.user.email],
          ["lost-contact-phone", state.user.phone || ""],
          ["found-contact-name", state.user.name],
          ["found-contact-email", state.user.email],
          ["found-contact-phone", state.user.phone || ""],
          ["inq-name", state.user.name],
          ["inq-email", state.user.email]
        ]
      : [
          ["lost-contact-name", ""],
          ["lost-contact-email", ""],
          ["lost-contact-phone", ""],
          ["found-contact-name", ""],
          ["found-contact-email", ""],
          ["found-contact-phone", ""],
          ["inq-name", ""],
          ["inq-email", ""]
        ];
    sets.forEach(([id, val]) => {
      const el = document.getElementById(id);
      if (el && (force || !el.value)) el.value = val;
    });
  }

  function openAuthModal(tab = "login") {
    switchAuthTab(tab);
    document.getElementById("auth-modal").classList.remove("hidden");
  }

  function closeModal(id) {
    document.getElementById(id).classList.add("hidden");
  }

  function switchAuthTab(tab) {
    const isLogin = tab === "login";
    document.getElementById("auth-tab-login").classList.toggle("active", isLogin);
    document.getElementById("auth-tab-register").classList.toggle("active", !isLogin);
    document.getElementById("form-login").classList.toggle("hidden", !isLogin);
    document.getElementById("form-register").classList.toggle("hidden", isLogin);
  }

  async function demoLogin(kind) {
    const email = kind === "admin" ? "admin@campus.edu" : "aarav@campus.edu";
    const password = kind === "admin" ? "Admin@123" : "Student@123";
    document.getElementById("login-email").value = email;
    document.getElementById("login-password").value = password;
    await submitLogin(email, password);
  }

  async function submitLogin(email, password) {
    try {
      const res = await api.request("/api/auth/login", {
        method: "POST",
        body: { email, password }
      });
      api.setSession(res.token, res.user);
      state.user = res.user;
      state.unreadCount = res.unreadNotifications || 0;
      renderNavAuth();
      updateReportAuthBanners();
      prefillContactForms(true);
      closeModal("auth-modal");
      toast(`Welcome back, ${res.user.name}!`, "success");

      if (res.user.role === "admin" && state.currentRoute === "home") {
        navigate("admin");
      } else if (state.currentRoute === "student") {
        loadStudentDashboard();
      } else if (state.currentRoute === "admin") {
        loadAdminDashboard();
      }
    } catch (err) {
      toast(err.message, "error");
    }
  }

  function logout() {
    api.clearSession();
    state.user = null;
    state.unreadCount = 0;
    renderNavAuth();
    updateReportAuthBanners();
    prefillContactForms(true);
    toast("You have been signed out.", "info");
    if (state.currentRoute === "admin" || state.currentRoute === "student") {
      navigate("home");
    }
  }

  // ---------- Home Data ----------
  async function loadHomeData() {
    try {
      const stats = await api.request("/api/stats");
      document.getElementById("stat-total-lost").textContent = stats.totalLost;
      document.getElementById("stat-total-found").textContent = stats.totalFound;
      document.getElementById("stat-matches").textContent = stats.successfulMatches;
      document.getElementById("stat-returned").textContent = stats.returnedItems;

      const lostEl = document.getElementById("home-recent-lost");
      const foundEl = document.getElementById("home-recent-found");

      lostEl.innerHTML = stats.recentLost.length
        ? stats.recentLost.map((r) => renderItemCard(r)).join("")
        : `<div class="card empty-state">No lost items reported yet.</div>`;

      foundEl.innerHTML = stats.recentFound.length
        ? stats.recentFound.map((r) => renderItemCard(r)).join("")
        : `<div class="card empty-state">No found items reported yet.</div>`;
    } catch (err) {
      toast("Failed to load campus statistics: " + err.message, "error");
    }
  }

  // ---------- Browse Reports ----------
  function bindBrowseFilters() {
    const searchInput = document.getElementById("browse-search");
    let debounceTimer;
    if (searchInput) {
      searchInput.addEventListener("input", () => {
        clearTimeout(debounceTimer);
        debounceTimer = setTimeout(() => {
          state.browseFilters.q = searchInput.value.trim();
          loadBrowseReports();
        }, 220);
      });
    }

    const typeTabs = document.getElementById("browse-type-tabs");
    if (typeTabs) {
      typeTabs.addEventListener("click", (e) => {
        const btn = e.target.closest("[data-type]");
        if (!btn) return;
        typeTabs.querySelectorAll(".filter-pill").forEach((b) => b.classList.remove("active"));
        btn.classList.add("active");
        state.browseFilters.type = btn.dataset.type;
        loadBrowseReports();
      });
    }

    const catChips = document.getElementById("browse-category-chips");
    if (catChips) {
      catChips.addEventListener("click", (e) => {
        const btn = e.target.closest("[data-cat]");
        if (!btn) return;
        catChips.querySelectorAll(".chip").forEach((b) => b.classList.remove("active"));
        btn.classList.add("active");
        state.browseFilters.category = btn.dataset.cat;
        loadBrowseReports();
      });
    }

    const statusSelect = document.getElementById("browse-status-filter");
    if (statusSelect) {
      statusSelect.addEventListener("change", () => {
        state.browseFilters.status = statusSelect.value;
        loadBrowseReports();
      });
    }
  }

  async function loadBrowseReports() {
    const { type, category, status, q } = state.browseFilters;
    const params = new URLSearchParams();
    if (type) params.set("type", type);
    if (category && category !== "All") params.set("category", category);
    if (status && status !== "All") params.set("status", status);
    if (q) params.set("q", q);

    try {
      const res = await api.request("/api/reports?" + params.toString());
      const grid = document.getElementById("browse-grid");
      const meta = document.getElementById("browse-results-meta");
      meta.textContent = `Showing ${res.count} verified campus report(s)`;

      grid.innerHTML = res.reports.length
        ? res.reports.map((r) => renderItemCard(r)).join("")
        : `<div class="card empty-state" style="grid-column:1/-1;">No matching items found. Try clearing your filters or reporting the item!</div>`;
    } catch (err) {
      toast(err.message, "error");
    }
  }

  function renderItemCard(r) {
    const statusBadgeClass = r.status === "Returned"
      ? "badge-returned"
      : (r.status === "Matched" ? "badge-matched" : "badge-pending");

    const imgHtml = r.imageUrl
      ? `<img class="item-thumb" src="${api.esc(r.imageUrl)}" alt="${api.esc(r.title)}" />`
      : "";

    return `
      <article class="item-card" onclick="app.openReportDetail('${api.esc(r.id)}')">
        <div class="item-card-top">
          <div style="display:flex;gap:6px;flex-wrap:wrap;">
            <span class="badge ${r.type === "lost" ? "badge-lost" : "badge-found"}">${r.type === "lost" ? "LOST" : "FOUND"}</span>
            <span class="badge badge-blue">${api.esc(r.category)}</span>
          </div>
          <span class="badge ${statusBadgeClass}">${api.esc(r.status)}</span>
        </div>
        ${imgHtml}
        <h4>${api.esc(r.title)}</h4>
        <p>${api.esc(r.description)}</p>
        <div class="item-meta">
          <span><strong>Location:</strong> ${api.esc(r.location)}</span>
          <span><strong>Date:</strong> ${api.formatDate(r.itemDate)}</span>
        </div>
      </article>
    `;
  }

  async function openReportDetail(reportId) {
    try {
      const res = await api.request("/api/reports");
      const r = res.reports.find((x) => x.id === reportId);
      if (!r) return;

      const body = document.getElementById("detail-modal-body");
      body.innerHTML = `
        <div style="display:flex;gap:8px;flex-wrap:wrap;margin-bottom:10px;">
          <span class="badge ${r.type === "lost" ? "badge-lost" : "badge-found"}">${r.type.toUpperCase()}</span>
          <span class="badge badge-blue">${api.esc(r.category)}</span>
          <span class="badge ${r.status === "Returned" ? "badge-returned" : (r.status === "Matched" ? "badge-matched" : "badge-pending")}">${api.esc(r.status)}</span>
        </div>
        <h2 style="margin:0 0 8px;">${api.esc(r.title)}</h2>
        ${r.imageUrl ? `<img src="${api.esc(r.imageUrl)}" alt="${api.esc(r.title)}" style="width:100%;max-height:280px;object-fit:cover;border-radius:12px;margin-bottom:14px;" />` : ""}
        <p style="color:var(--text-muted);">${api.esc(r.description)}</p>
        <div class="card" style="background:var(--surface-alt);margin:14px 0;">
          <div><strong>Location:</strong> ${api.esc(r.location)}</div>
          <div><strong>Date ${r.type === "lost" ? "Lost" : "Found"}:</strong> ${api.formatDate(r.itemDate)}</div>
          <div><strong>Reported By:</strong> ${api.esc(r.contactName)} (${api.esc(r.contactEmail)})</div>
          <div><strong>Report ID:</strong> <code>${api.esc(r.id)}</code></div>
        </div>
        <div style="display:flex;gap:10px;justify-content:flex-end;flex-wrap:wrap;">
          <button class="btn btn-secondary" onclick="app.closeModal('detail-modal')">Close</button>
          <button class="btn btn-primary" onclick="app.requestPickupFor('${api.esc(r.id)}','${api.esc(r.title)}')">Contact Campus Office</button>
        </div>
      `;
      document.getElementById("detail-modal").classList.remove("hidden");
    } catch (err) {
      toast(err.message, "error");
    }
  }

  function requestPickupFor(reportId, title) {
    closeModal("detail-modal");
    navigate("office");
    document.getElementById("inq-report-id").value = reportId;
    document.getElementById("inq-subject").value = `Inquiry regarding: ${title}`;
  }

  // ---------- Forms & Uploads ----------
  function bindForms() {
    // Quick location chips
    document.querySelectorAll(".quick-locs").forEach((wrap) => {
      wrap.addEventListener("click", (e) => {
        const chip = e.target.closest(".mini-chip");
        if (!chip) return;
        const input = document.getElementById(wrap.dataset.target);
        if (input) input.value = chip.textContent;
      });
    });

    // Image handlers
    setupImagePicker("lost");
    setupImagePicker("found");

    // Report Lost submit
    document.getElementById("form-report-lost").addEventListener("submit", (e) => {
      e.preventDefault();
      handleReportSubmit("lost");
    });

    // Report Found submit
    document.getElementById("form-report-found").addEventListener("submit", (e) => {
      e.preventDefault();
      handleReportSubmit("found");
    });

    // Login submit
    document.getElementById("form-login").addEventListener("submit", async (e) => {
      e.preventDefault();
      const email = document.getElementById("login-email").value.trim();
      const password = document.getElementById("login-password").value;
      await submitLogin(email, password);
    });

    // Register submit
    document.getElementById("form-register").addEventListener("submit", async (e) => {
      e.preventDefault();
      try {
        const body = {
          name: document.getElementById("reg-name").value.trim(),
          studentId: document.getElementById("reg-student-id").value.trim(),
          department: document.getElementById("reg-dept").value.trim(),
          email: document.getElementById("reg-email").value.trim(),
          phone: document.getElementById("reg-phone").value.trim(),
          password: document.getElementById("reg-password").value
        };
        const res = await api.request("/api/auth/register", { method: "POST", body });
        api.setSession(res.token, res.user);
        state.user = res.user;
        state.unreadCount = 0;
        renderNavAuth();
        updateReportAuthBanners();
        prefillContactForms();
        closeModal("auth-modal");
        toast(res.message, "success");
      } catch (err) {
        toast(err.message, "error");
      }
    });

    // Office inquiry submit
    document.getElementById("form-office-inquiry").addEventListener("submit", async (e) => {
      e.preventDefault();
      try {
        const body = {
          name: document.getElementById("inq-name").value.trim(),
          email: document.getElementById("inq-email").value.trim(),
          reportId: document.getElementById("inq-report-id").value.trim(),
          preferredPickupTime: document.getElementById("inq-pickup-time").value.trim(),
          subject: document.getElementById("inq-subject").value.trim(),
          message: document.getElementById("inq-message").value.trim()
        };
        const res = await api.request("/api/office/inquiries", { method: "POST", body });
        toast(res.message, "success");
        document.getElementById("inq-message").value = "";
        document.getElementById("inq-subject").value = "";
      } catch (err) {
        toast(err.message, "error");
      }
    });
  }

  function setupImagePicker(prefix) {
    const input = document.getElementById(`${prefix}-image`);
    if (!input) return;
    input.addEventListener("change", async () => {
      const file = input.files[0];
      if (!file) return;
      if (file.size > 5 * 1024 * 1024) {
        toast("Image must be smaller than 5 MB.", "error");
        input.value = "";
        return;
      }
      try {
        const b64 = await api.fileToBase64(file);
        state.uploadedImages[prefix] = { base64: b64, fileName: file.name };
        document.getElementById(`${prefix}-preview-img`).src = b64;
        document.getElementById(`${prefix}-upload-preview`).classList.remove("hidden");
        document.getElementById(`${prefix}-upload-placeholder`).classList.add("hidden");
      } catch (err) {
        toast(err.message, "error");
      }
    });
  }

  function clearImage(prefix) {
    state.uploadedImages[prefix] = null;
    const input = document.getElementById(`${prefix}-image`);
    if (input) input.value = "";
    document.getElementById(`${prefix}-upload-preview`).classList.add("hidden");
    document.getElementById(`${prefix}-upload-placeholder`).classList.remove("hidden");
  }

  async function handleReportSubmit(type) {
    if (!state.user) {
      toast("Please sign in first to submit a report.", "error");
      openAuthModal("login");
      return;
    }

    const title = document.getElementById(`${type}-title`).value.trim();
    const category = document.getElementById(`${type}-category`).value;
    const description = document.getElementById(`${type}-description`).value.trim();
    const location = document.getElementById(`${type}-location`).value.trim();
    const itemDate = document.getElementById(`${type}-date`).value;
    const contactName = document.getElementById(`${type}-contact-name`).value.trim();
    const contactEmail = document.getElementById(`${type}-contact-email`).value.trim();
    const contactPhone = document.getElementById(`${type}-contact-phone`).value.trim();

    if (title.length < 2 || !category || description.length < 8 || location.length < 2 || !itemDate || !contactName || !contactEmail) {
      toast("Please complete all required fields (description must be at least 8 characters).", "error");
      return;
    }

    const btn = document.getElementById(`${type}-submit-btn`);
    btn.disabled = true;
    btn.textContent = "Submitting & Running AI Match...";

    try {
      const img = state.uploadedImages[type];
      const res = await api.request("/api/reports", {
        method: "POST",
        body: {
          type,
          title,
          category,
          description,
          location,
          itemDate,
          contactName,
          contactEmail,
          contactPhone,
          imageBase64: img ? img.base64 : "",
          imageFileName: img ? img.fileName : ""
        }
      });

      // Reset item fields
      document.getElementById(`form-report-${type}`).reset();
      initDefaultDates();
      clearImage(type);
      prefillContactForms();
      await refreshSession();

      showSubmissionConfirmationModal(res);
      if (res.matchesFound > 0) {
        toast("Possible Match Found! Check the confirmation details.", "match");
      } else {
        toast("Report submitted successfully!", "success");
      }
    } catch (err) {
      toast(err.message, "error");
    } finally {
      btn.disabled = false;
      btn.textContent = "Submit Report";
    }
  }

  function showSubmissionConfirmationModal(res) {
    const r = res.report;
    const matchesHtml = (res.matches && res.matches.length > 0)
      ? `
        <div class="info-callout" style="background:#eef2ff;border-left-color:var(--indigo-600);margin:14px 0;">
          <strong>Possible Match Found! (${res.matches.length} Match${res.matches.length > 1 ? "es" : ""})</strong>
          <p>Our AI similarity engine detected potential matching report(s) right away:</p>
        </div>
        ${res.matches.map((item) => `
          <div class="match-card" style="margin-bottom:10px;">
            <div class="match-card-header">
              <strong>${api.esc(item.counterpart ? item.counterpart.title : "Matching Item")}</strong>
              <span class="match-score-pill">${item.match.similarityScore}% ${api.esc(item.match.confidenceLabel)}</span>
            </div>
            <p style="margin:0 0 6px;font-size:0.88rem;color:var(--text-muted);">${api.esc(item.counterpart ? item.counterpart.description : "")}</p>
            <small class="hint">Location: ${api.esc(item.counterpart ? item.counterpart.location : "")} &bull; Keywords: ${(item.match.matchedKeywords || []).map(api.esc).join(", ")}</small>
          </div>
        `).join("")}
      `
      : `<p style="color:var(--text-muted);">No matching report found yet. You will receive a <strong>"Possible Match Found!"</strong> alert automatically if a matching item is submitted.</p>`;

    document.getElementById("detail-modal-body").innerHTML = `
      <span class="badge badge-found">Submission Confirmed</span>
      <h2 style="margin:8px 0;">Report Submitted Successfully</h2>
      <p>Your ${api.esc(r.type)} report for <strong>${api.esc(r.title)}</strong> has been saved (ID: <code>${api.esc(r.id)}</code>).</p>
      ${matchesHtml}
      <div style="display:flex;gap:10px;justify-content:flex-end;margin-top:16px;flex-wrap:wrap;">
        <button class="btn btn-secondary" onclick="app.closeModal('detail-modal')">Close</button>
        <button class="btn btn-primary" onclick="app.closeModal('detail-modal'); app.navigate('student');">Go to Student Dashboard</button>
      </div>
    `;
    document.getElementById("detail-modal").classList.remove("hidden");
  }

  // ---------- Student Dashboard ----------
  async function loadStudentDashboard() {
    const gate = document.getElementById("student-guest-gate");
    const content = document.getElementById("student-dashboard-content");

    if (!state.user) {
      gate.classList.remove("hidden");
      content.classList.add("hidden");
      return;
    }

    gate.classList.add("hidden");
    content.classList.remove("hidden");

    try {
      const data = await api.request("/api/student/dashboard");
      state.unreadCount = data.unreadCount || 0;
      renderNavAuth();

      document.getElementById("student-stats-grid").innerHTML = `
        <div class="stat-card"><div class="stat-icon blue">L</div><div><div class="stat-value">${data.lostReports.length}</div><div class="stat-label">My Lost Reports</div></div></div>
        <div class="stat-card"><div class="stat-icon teal">F</div><div><div class="stat-value">${data.foundReports.length}</div><div class="stat-label">My Found Reports</div></div></div>
        <div class="stat-card"><div class="stat-icon indigo">AI</div><div><div class="stat-value">${data.matches.length}</div><div class="stat-label">Possible Matches</div></div></div>
        <div class="stat-card"><div class="stat-icon green">!</div><div><div class="stat-value">${data.unreadCount}</div><div class="stat-label">Unread Alerts</div></div></div>
      `;

      // Notifications
      const notifEl = document.getElementById("student-notifications-list");
      notifEl.innerHTML = data.notifications.length
        ? data.notifications.map((n) => `
            <div class="notif-item ${n.isRead ? "" : "unread"}">
              <div class="notif-item-top">
                <strong>${api.esc(n.title)}</strong>
                <small class="hint">${api.formatDate(n.createdAt)}</small>
              </div>
              <p style="margin:0 0 6px;font-size:0.86rem;">${api.esc(n.message)}</p>
              ${!n.isRead ? `<button class="btn btn-xs btn-secondary" onclick="app.markNotificationRead('${api.esc(n.id)}')">Mark Read</button>` : `<small class="hint">Read</small>`}
            </div>
          `).join("")
        : `<div class="empty-state">No notifications yet.</div>`;

      // Matches
      const matchEl = document.getElementById("student-matches-list");
      matchEl.innerHTML = data.matches.length
        ? data.matches.map((entry) => {
            const m = entry.match;
            const lost = entry.lostReport || {};
            const found = entry.foundReport || {};
            return `
              <div class="match-card">
                <div class="match-card-header">
                  <div>
                    <span class="match-score-pill">${m.similarityScore}% ${api.esc(m.confidenceLabel)}</span>
                    <span class="badge badge-blue" style="margin-left:6px;">${api.esc(m.status)}</span>
                  </div>
                  <small class="hint">Keywords: ${(m.matchedKeywords || []).map(api.esc).join(", ")}</small>
                </div>
                <div class="match-pair-grid">
                  <div class="mini-report lost">
                    <span class="mini-tag lost">LOST REPORT</span>
                    <strong>${api.esc(lost.title)}</strong>
                    <p>${api.esc(lost.description)}</p>
                    <small>${api.esc(lost.location)} &bull; ${api.esc(lost.contactName)} (${api.esc(lost.contactEmail)})</small>
                  </div>
                  <div class="mini-report found">
                    <span class="mini-tag found">FOUND REPORT</span>
                    <strong>${api.esc(found.title)}</strong>
                    <p>${api.esc(found.description)}</p>
                    <small>${api.esc(found.location)} &bull; ${api.esc(found.contactName)} (${api.esc(found.contactEmail)})</small>
                  </div>
                </div>
                <div style="margin-top:10px;display:flex;justify-content:flex-end;">
                  <button class="btn btn-xs btn-primary" onclick="app.requestPickupFor('${api.esc(lost.id || found.id)}','${api.esc(lost.title || found.title)}')">Coordinate Collection with Office</button>
                </div>
              </div>
            `;
          }).join("")
        : `<div class="empty-state">No possible matches detected for your reports yet.</div>`;

      // My Lost & Found lists
      document.getElementById("student-lost-list").innerHTML = renderStudentReportRows(data.lostReports, "lost");
      document.getElementById("student-found-list").innerHTML = renderStudentReportRows(data.foundReports, "found");
    } catch (err) {
      toast(err.message, "error");
    }
  }

  function renderStudentReportRows(list, type) {
    if (!list.length) {
      return `<div class="empty-state">You haven't submitted any ${type} reports yet.</div>`;
    }
    return list.map((r) => `
      <div class="report-row-card">
        <div class="report-row-top">
          <strong>${api.esc(r.title)}</strong>
          <div style="display:flex;gap:6px;">
            <span class="badge ${r.status === "Returned" ? "badge-returned" : (r.status === "Matched" ? "badge-matched" : "badge-pending")}">${api.esc(r.status)}</span>
            <span class="badge ${r.moderationStatus === "Rejected" ? "badge-rejected" : "badge-blue"}">${api.esc(r.moderationStatus)}</span>
          </div>
        </div>
        <p style="margin:0;font-size:0.86rem;color:var(--text-muted);">${api.esc(r.description)}</p>
        <small class="hint">${api.esc(r.category)} &bull; ${api.esc(r.location)} &bull; ${api.formatDate(r.itemDate)}</small>
      </div>
    `).join("");
  }

  async function markNotificationRead(id) {
    await api.request("/api/notifications/read", { method: "POST", body: { notificationId: id } });
    loadStudentDashboard();
  }

  async function markAllNotificationsRead() {
    await api.request("/api/notifications/read", { method: "POST", body: {} });
    toast("All notifications marked as read.", "success");
    loadStudentDashboard();
  }

  // ---------- Admin Dashboard ----------
  function bindAdminControls() {
    const tabs = document.getElementById("admin-tabs");
    if (tabs) {
      tabs.addEventListener("click", (e) => {
        const btn = e.target.closest("[data-tab]");
        if (!btn) return;
        state.adminTab = btn.dataset.tab;
        tabs.querySelectorAll(".tab-btn").forEach((b) => b.classList.remove("active"));
        btn.classList.add("active");
        ["reports", "matches", "inquiries"].forEach((t) => {
          document.getElementById("admin-tab-" + t).classList.toggle("hidden", t !== state.adminTab);
        });
      });
    }

    ["admin-mod-filter", "admin-type-filter"].forEach((id) => {
      const el = document.getElementById(id);
      if (el) el.addEventListener("change", renderAdminReportsTable);
    });
  }

  async function loadAdminDashboard() {
    const denied = document.getElementById("admin-access-denied");
    const content = document.getElementById("admin-dashboard-content");
    const rescanBtn = document.getElementById("admin-rescan-btn");

    if (!state.user || state.user.role !== "admin") {
      denied.classList.remove("hidden");
      content.classList.add("hidden");
      if (rescanBtn) rescanBtn.classList.add("hidden");
      return;
    }

    denied.classList.add("hidden");
    content.classList.remove("hidden");
    if (rescanBtn) rescanBtn.classList.remove("hidden");

    try {
      const data = await api.request("/api/admin/overview");
      state.adminData = data;
      const s = data.stats;

      document.getElementById("admin-stats-grid").innerHTML = `
        <div class="stat-card"><div class="stat-icon blue">R</div><div><div class="stat-value">${s.totalReports}</div><div class="stat-label">Total Reports (${s.totalLost}L / ${s.totalFound}F)</div></div></div>
        <div class="stat-card"><div class="stat-icon teal">Q</div><div><div class="stat-value">${s.pendingReview}</div><div class="stat-label">Pending Review</div></div></div>
        <div class="stat-card"><div class="stat-icon indigo">M</div><div><div class="stat-value">${s.activeMatches}</div><div class="stat-label">Active AI Matches</div></div></div>
        <div class="stat-card"><div class="stat-icon green">OK</div><div><div class="stat-value">${s.returnedItems}</div><div class="stat-label">Returned Items</div></div></div>
      `;

      renderAdminReportsTable();
      renderAdminMatches();
      renderAdminInquiries();
    } catch (err) {
      toast(err.message, "error");
    }
  }

  function renderAdminReportsTable() {
    if (!state.adminData) return;
    const modFilter = document.getElementById("admin-mod-filter").value;
    const typeFilter = document.getElementById("admin-type-filter").value;

    let list = state.adminData.reports;
    if (modFilter !== "All") list = list.filter((r) => r.moderationStatus === modFilter);
    if (typeFilter !== "All") list = list.filter((r) => r.type === typeFilter);

    const wrap = document.getElementById("admin-reports-table");
    if (!list.length) {
      wrap.innerHTML = `<div class="empty-state">No reports match the selected filter.</div>`;
      return;
    }

    wrap.innerHTML = `
      <table class="data-table">
        <thead>
          <tr>
            <th>Item</th>
            <th>Type / Cat</th>
            <th>Location &amp; Date</th>
            <th>Reporter</th>
            <th>Status</th>
            <th>Review</th>
            <th>Actions</th>
          </tr>
        </thead>
        <tbody>
          ${list.map((r) => `
            <tr>
              <td>
                <strong>${api.esc(r.title)}</strong><br/>
                <small class="hint">${api.esc(r.description.slice(0, 75))}${r.description.length > 75 ? "..." : ""}</small>
              </td>
              <td>
                <span class="badge ${r.type === "lost" ? "badge-lost" : "badge-found"}">${r.type.toUpperCase()}</span><br/>
                <small>${api.esc(r.category)}</small>
              </td>
              <td>${api.esc(r.location)}<br/><small class="hint">${api.formatDate(r.itemDate)}</small></td>
              <td>${api.esc(r.contactName)}<br/><small class="hint">${api.esc(r.contactEmail)}</small></td>
              <td><span class="badge ${r.status === "Returned" ? "badge-returned" : (r.status === "Matched" ? "badge-matched" : "badge-pending")}">${api.esc(r.status)}</span></td>
              <td><span class="badge ${r.moderationStatus === "Rejected" ? "badge-rejected" : (r.moderationStatus === "PendingReview" ? "badge-pending" : "badge-found")}">${api.esc(r.moderationStatus)}</span></td>
              <td>
                <div class="btn-group">
                  <button class="btn btn-xs btn-success" onclick="app.adminReviewReport('${api.esc(r.id)}','Approved','')">Approve</button>
                  <button class="btn btn-xs btn-danger" onclick="app.adminReviewReport('${api.esc(r.id)}','Rejected','')">Reject</button>
                  <button class="btn btn-xs btn-secondary" onclick="app.adminReviewReport('${api.esc(r.id)}','','Returned')">Mark Returned</button>
                </div>
              </td>
            </tr>
          `).join("")}
        </tbody>
      </table>
    `;
  }

  function renderAdminMatches() {
    const wrap = document.getElementById("admin-matches-list");
    const list = state.adminData ? state.adminData.matches : [];
    if (!list.length) {
      wrap.innerHTML = `<div class="empty-state">No AI matches recorded yet.</div>`;
      return;
    }

    wrap.innerHTML = list.map((entry) => {
      const m = entry.match;
      const lost = entry.lostReport || {};
      const found = entry.foundReport || {};
      return `
        <div class="match-card">
          <div class="match-card-header">
            <div>
              <span class="match-score-pill">${m.similarityScore}% ${api.esc(m.confidenceLabel)}</span>
              <span class="badge badge-blue" style="margin-left:6px;">${api.esc(m.status)}</span>
            </div>
            <div class="btn-group">
              <button class="btn btn-xs btn-primary" onclick="app.adminMatchAction('${api.esc(m.id)}','Confirmed')">Confirm Match</button>
              <button class="btn btn-xs btn-success" onclick="app.adminMatchAction('${api.esc(m.id)}','Returned')">Mark Returned</button>
              <button class="btn btn-xs btn-danger" onclick="app.adminMatchAction('${api.esc(m.id)}','Dismissed')">Dismiss</button>
            </div>
          </div>
          <div class="match-pair-grid">
            <div class="mini-report lost">
              <span class="mini-tag lost">LOST</span>
              <strong>${api.esc(lost.title)}</strong>
              <p>${api.esc(lost.description)}</p>
              <small>${api.esc(lost.location)} &bull; ${api.esc(lost.contactName)}</small>
            </div>
            <div class="mini-report found">
              <span class="mini-tag found">FOUND</span>
              <strong>${api.esc(found.title)}</strong>
              <p>${api.esc(found.description)}</p>
              <small>${api.esc(found.location)} &bull; ${api.esc(found.contactName)}</small>
            </div>
          </div>
        </div>
      `;
    }).join("");
  }

  function renderAdminInquiries() {
    const wrap = document.getElementById("admin-inquiries-list");
    const list = state.adminData ? state.adminData.inquiries : [];
    if (!list.length) {
      wrap.innerHTML = `<div class="empty-state">No office inquiries yet.</div>`;
      return;
    }
    wrap.innerHTML = `
      <table class="data-table">
        <thead>
          <tr><th>Student</th><th>Subject &amp; Message</th><th>Pickup Time</th><th>Status</th><th>Action</th></tr>
        </thead>
        <tbody>
          ${list.map((i) => `
            <tr>
              <td><strong>${api.esc(i.name)}</strong><br/><small class="hint">${api.esc(i.email)}</small></td>
              <td><strong>${api.esc(i.subject)}</strong><br/><small>${api.esc(i.message)}</small></td>
              <td>${api.esc(i.preferredPickupTime || "Flexible")}</td>
              <td><span class="badge badge-blue">${api.esc(i.status)}</span></td>
              <td>
                <div class="btn-group">
                  <button class="btn btn-xs btn-secondary" onclick="app.adminUpdateInquiry('${api.esc(i.id)}','Scheduled')">Schedule</button>
                  <button class="btn btn-xs btn-success" onclick="app.adminUpdateInquiry('${api.esc(i.id)}','Resolved')">Resolve</button>
                </div>
              </td>
            </tr>
          `).join("")}
        </tbody>
      </table>
    `;
  }

  async function adminReviewReport(reportId, moderationStatus, status) {
    try {
      const res = await api.request("/api/admin/reports/review", {
        method: "POST",
        body: { reportId, moderationStatus, status }
      });
      toast(res.message, "success");
      loadAdminDashboard();
    } catch (err) {
      toast(err.message, "error");
    }
  }

  async function adminMatchAction(matchId, action) {
    try {
      const res = await api.request("/api/admin/matches/action", {
        method: "POST",
        body: { matchId, action }
      });
      toast(res.message, "success");
      loadAdminDashboard();
    } catch (err) {
      toast(err.message, "error");
    }
  }

  async function adminRescanAi() {
    try {
      const res = await api.request("/api/admin/ai/rescan", { method: "POST", body: {} });
      toast(res.message, res.newMatches > 0 ? "match" : "info");
      loadAdminDashboard();
    } catch (err) {
      toast(err.message, "error");
    }
  }

  async function adminUpdateInquiry(id, status) {
    try {
      const res = await api.request("/api/admin/inquiries/update", {
        method: "POST",
        body: { id, status }
      });
      toast(res.message, "success");
      loadAdminDashboard();
    } catch (err) {
      toast(err.message, "error");
    }
  }

  // ---------- Toast ----------
  function toast(message, type = "info") {
    const container = document.getElementById("toast-container");
    const el = document.createElement("div");
    el.className = `toast ${type}`;
    el.textContent = message;
    container.appendChild(el);
    setTimeout(() => {
      el.remove();
    }, 4500);
  }

  document.addEventListener("DOMContentLoaded", init);

  return {
    navigate,
    openAuthModal,
    closeModal,
    switchAuthTab,
    demoLogin,
    logout,
    clearImage,
    openReportDetail,
    requestPickupFor,
    markNotificationRead,
    markAllNotificationsRead,
    adminReviewReport,
    adminMatchAction,
    adminRescanAi,
    adminUpdateInquiry,
    toast
  };
})();
