const aiPreview = (() => {
  const presets = {
    bottle: {
      lostTitle: "Black Water Bottle",
      lostCat: "Accessories",
      lostLoc: "Near Central Library",
      lostDesc: "I lost my black water bottle near the library. It has a matte finish and silver cap.",
      foundTitle: "Black Bottle",
      foundCat: "Accessories",
      foundLoc: "Outside Central Library",
      foundDesc: "Black bottle discovered outside the library. Matte insulated flask."
    },
    airpods: {
      lostTitle: "Apple AirPods Pro Case",
      lostCat: "Electronics",
      lostLoc: "Block B, Lecture Hall 204",
      lostDesc: "Lost white AirPods Pro charging case with a navy blue silicone cover in Lecture Hall 204.",
      foundTitle: "White Earbuds Charging Case",
      foundCat: "Electronics",
      foundLoc: "Block B, Second Floor Hallway",
      foundDesc: "Found white wireless earbuds case inside a dark blue silicone sleeve near Room 204."
    },
    mismatch: {
      lostTitle: "Data Structures Textbook",
      lostCat: "Books",
      lostLoc: "CS Lab 3",
      lostDesc: "Left my thick blue Data Structures textbook by Cormen in Computer Lab 3.",
      foundTitle: "Silver Hostel Keychain",
      foundCat: "Other",
      foundLoc: "Hostel Block C Gate",
      foundDesc: "Picked up 3 silver keys with a red leather tag outside Hostel Block C."
    }
  };

  function loadPreset(name) {
    const p = presets[name];
    if (!p) return;
    document.getElementById("ai-lost-title").value = p.lostTitle;
    document.getElementById("ai-lost-cat").value = p.lostCat;
    document.getElementById("ai-lost-loc").value = p.lostLoc;
    document.getElementById("ai-lost-desc").value = p.lostDesc;

    document.getElementById("ai-found-title").value = p.foundTitle;
    document.getElementById("ai-found-cat").value = p.foundCat;
    document.getElementById("ai-found-loc").value = p.foundLoc;
    document.getElementById("ai-found-desc").value = p.foundDesc;
    runComparison();
  }

  async function runComparison() {
    const btn = document.getElementById("ai-compare-btn");
    const panel = document.getElementById("ai-result-panel");
    btn.disabled = true;
    btn.textContent = "Analyzing Similarity...";

    try {
      const payload = {
        lostTitle: document.getElementById("ai-lost-title").value,
        lostCategory: document.getElementById("ai-lost-cat").value,
        lostLocation: document.getElementById("ai-lost-loc").value,
        lostDesc: document.getElementById("ai-lost-desc").value,
        foundTitle: document.getElementById("ai-found-title").value,
        foundCategory: document.getElementById("ai-found-cat").value,
        foundLocation: document.getElementById("ai-found-loc").value,
        foundDesc: document.getElementById("ai-found-desc").value
      };

      const res = await api.request("/api/ai/compare", { method: "POST", body: payload });
      const keywordsHtml = (res.matchedKeywords && res.matchedKeywords.length)
        ? res.matchedKeywords.map((k) => `<span class="keyword-pill">${api.esc(k)}</span>`).join("")
        : `<span class="hint">No strong shared keywords detected</span>`;

      const b = res.breakdown || {};
      const highClass = res.similarityScore >= 60 ? "high" : "";

      panel.innerHTML = `
        <div class="ai-score-banner">
          <div style="display:flex;align-items:center;gap:16px;">
            <div class="score-circle ${highClass}">${res.similarityScore}%</div>
            <div>
              <span class="badge ${res.isMatch ? "badge-found" : "badge-pending"}">
                ${res.isMatch ? "Possible Match Found!" : "Low Similarity (Below " + res.threshold + "% Threshold)"}
              </span>
              <h3 style="margin:6px 0 2px;">${api.esc(res.confidenceLabel)}</h3>
              <small class="hint">Engine: ${api.esc(res.engineMode)}</small>
            </div>
          </div>
          <div>
            ${res.isMatch
              ? `<span class="notif-alert-chip">Alert would be sent to both reporters</span>`
              : `<span class="badge badge-rejected">No automatic match alert triggered</span>`}
          </div>
        </div>

        <div class="breakdown-grid">
          <div class="breakdown-item">
            <small>Item Name (30%)</small>
            <strong>${b.nameScore || 0}%</strong>
            <div class="progress-track"><div class="progress-fill" style="width:${b.nameScore || 0}%"></div></div>
          </div>
          <div class="breakdown-item">
            <small>Description TF-IDF (40%)</small>
            <strong>${b.descriptionScore || 0}%</strong>
            <div class="progress-track"><div class="progress-fill" style="width:${b.descriptionScore || 0}%"></div></div>
          </div>
          <div class="breakdown-item">
            <small>Category Affinity (15%)</small>
            <strong>${b.categoryScore || 0}%</strong>
            <div class="progress-track"><div class="progress-fill" style="width:${b.categoryScore || 0}%"></div></div>
          </div>
          <div class="breakdown-item">
            <small>Location Match (15%)</small>
            <strong>${b.locationScore || 0}%</strong>
            <div class="progress-track"><div class="progress-fill" style="width:${b.locationScore || 0}%"></div></div>
          </div>
        </div>

        <div>
          <strong style="font-size:0.88rem;">Matched Canonical Keywords:</strong>
          <div class="keywords-row">${keywordsHtml}</div>
        </div>
      `;
      panel.classList.remove("hidden");
    } catch (err) {
      app.toast(err.message, "error");
    } finally {
      btn.disabled = false;
      btn.textContent = "Run AI Similarity Analysis";
    }
  }

  return { loadPreset, runComparison };
})();
