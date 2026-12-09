(() => {
  const apiBase = (window.T12CAZA_CONFIG?.apiBaseUrl || "http://localhost:5080").replace(/\/+$/, "");
  const elements = {
    apiDot: document.getElementById("api-dot"),
    apiStatus: document.getElementById("api-status"),
    apiAddress: document.getElementById("api-address"),
    deviceCount: document.getElementById("device-count"),
    listCount: document.getElementById("list-count"),
    statDevices: document.getElementById("stat-devices"),
    statPoints: document.getElementById("stat-points"),
    list: document.getElementById("device-list"),
    toast: document.getElementById("toast"),
    createDialog: document.getElementById("create-dialog"),
    createForm: document.getElementById("create-form"),
    createError: document.getElementById("create-error"),
    detailsDialog: document.getElementById("device-dialog"),
    details: document.getElementById("device-details")
  };
  let devices = [];
  let refreshTimer;

  async function request(path, options = {}) {
    const response = await fetch(`${apiBase}${path}`, {
      ...options,
      headers: { "Content-Type": "application/json", ...options.headers }
    });
    if (!response.ok) {
      const body = await response.json().catch(() => ({}));
      throw new Error(body.error || `API request failed (${response.status})`);
    }
    return response.status === 204 ? null : response.json();
  }

  function escapeHtml(value) {
    return String(value).replace(/[&<>"']/g, character => ({
      "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;"
    })[character]);
  }

  function toast(message) {
    elements.toast.textContent = message;
    elements.toast.classList.add("visible");
    clearTimeout(toast.timer);
    toast.timer = setTimeout(() => elements.toast.classList.remove("visible"), 2300);
  }

  function copy(text) {
    navigator.clipboard.writeText(text).then(() => toast("Copied to clipboard")).catch(() => toast("Could not access clipboard"));
  }

  function formatRelative(value) {
    const seconds = Math.max(0, Math.floor((Date.now() - new Date(value).getTime()) / 1000));
    if (seconds < 10) return "Just now";
    if (seconds < 60) return `${seconds}s ago`;
    if (seconds < 3600) return `${Math.floor(seconds / 60)}m ago`;
    if (seconds < 86400) return `${Math.floor(seconds / 3600)}h ago`;
    return new Date(value).toLocaleDateString();
  }

  function renderDevices(telemetryByDevice = new Map()) {
    elements.statDevices.textContent = devices.length;
    elements.deviceCount.textContent = devices.length;
    elements.listCount.textContent = `(${devices.length})`;
    if (!devices.length) {
      elements.list.innerHTML = '<div class="empty-state"><div class="empty-icon">◈</div><strong>No devices yet</strong><span>Add your first device to start collecting telemetry.</span></div>';
      return;
    }

    elements.list.innerHTML = devices.map(device => {
      const points = telemetryByDevice.get(device.id) || [];
      const latest = points[0];
      const metrics = latest
        ? Object.entries(latest.values).slice(0, 4).map(([key, value]) =>
          `<span class="metric-chip"><strong>${escapeHtml(key)}</strong><span>${escapeHtml(JSON.stringify(value))}</span></span>`).join("")
        : '<span class="preview-label">WAITING FOR TELEMETRY</span>';
      return `<article class="device-card">
        <div class="device-main">
          <div class="device-title"><span class="device-glyph">◈</span><span><span class="device-name">${escapeHtml(device.name)}</span><span class="device-subtitle">${escapeHtml(device.id.slice(0, 12))}…</span></span></div>
          <span class="device-type">${escapeHtml(device.type)}</span>
          <span class="activity"><i class="activity-dot"></i>${latest ? `Seen ${formatRelative(latest.timestamp)}` : "No data received"}</span>
          <div class="device-actions"><button class="small-button" data-action="details" data-id="${escapeHtml(device.id)}">Details</button><button class="small-button primary-mini" data-action="sample" data-id="${escapeHtml(device.id)}">Send data</button></div>
        </div>
        <div class="device-preview"><span class="preview-label">LATEST DATA</span>${metrics}</div>
      </article>`;
    }).join("");
  }

  async function refresh() {
    try {
      devices = await request("/api/devices");
      elements.apiDot.classList.remove("offline");
      elements.apiStatus.textContent = "Connected";
      elements.apiAddress.textContent = new URL(apiBase).host;
      const results = await Promise.all(devices.map(async device => {
        try {
          return [device.id, await request(`/api/telemetry/${encodeURIComponent(device.id)}?limit=1`)];
        } catch {
          return [device.id, []];
        }
      }));
      const telemetry = new Map(results);
      elements.statPoints.textContent = results.reduce((sum, [, points]) => sum + points.length, 0);
      renderDevices(telemetry);
      if (elements.detailsDialog.open) {
        const selected = devices.find(device => device.id === elements.detailsDialog.dataset.deviceId);
        if (selected) await showDetails(selected);
      }
    } catch (error) {
      elements.apiDot.classList.add("offline");
      elements.apiStatus.textContent = "Offline";
      elements.apiAddress.textContent = error.message;
      elements.statPoints.textContent = "—";
      elements.statDevices.textContent = "—";
      elements.list.innerHTML = `<div class="empty-state"><strong>API unavailable</strong><span>${escapeHtml(error.message)}</span></div>`;
    }
  }

  function telemetryCommand(device) {
    const payload = JSON.stringify({ temperature: 22.4, humidity: 48.2 });
    return `curl -X POST "${apiBase}/api/v1/${device.token}/telemetry" \\
  -H "Content-Type: application/json" \\
  -d '${payload}'`;
  }

  async function showDetails(device) {
    elements.detailsDialog.dataset.deviceId = device.id;
    const [attributes, telemetry] = await Promise.all([
      request(`/api/devices/${encodeURIComponent(device.id)}/attributes`),
      request(`/api/telemetry/${encodeURIComponent(device.id)}?limit=8`)
    ]);
    const attributeRows = scope => {
      const entries = Object.entries(attributes[scope] || {});
      return entries.length
        ? `<div class="attribute-table">${entries.map(([key, value]) => `<span>${escapeHtml(key)}</span><span>${escapeHtml(JSON.stringify(value))}</span>`).join("")}</div>`
        : '<span class="device-subtitle">No attributes set</span>';
    };
    const readings = telemetry.length
      ? telemetry.map(point => `<div class="detail-block"><div class="detail-label">${escapeHtml(new Date(point.timestamp).toLocaleString())}</div><div class="attribute-table">${Object.entries(point.values).map(([key, value]) => `<span>${escapeHtml(key)}</span><span>${escapeHtml(JSON.stringify(value))}</span>`).join("")}</div></div>`).join("")
      : '<div class="detail-block device-subtitle">No telemetry received yet.</div>';
    elements.details.innerHTML = `
      <div class="detail-header"><div class="dialog-eyebrow">DEVICE DETAILS</div><h2>${escapeHtml(device.name)}</h2><p class="dialog-copy">${escapeHtml(device.type)} · created ${new Date(device.createdAt).toLocaleString()}</p></div>
      <div class="detail-grid">
        <div class="detail-block"><div class="detail-label">DEVICE ID</div><div class="detail-value-row"><span class="detail-value">${escapeHtml(device.id)}</span><button class="small-button" data-copy="${escapeHtml(device.id)}">Copy</button></div></div>
        <div class="detail-block"><div class="detail-label">DEVICE TOKEN · KEEP PRIVATE</div><div class="detail-value-row"><span class="detail-value">${escapeHtml(device.token)}</span><button class="small-button" data-copy="${escapeHtml(device.token)}">Copy</button></div></div>
        <div class="detail-block"><div class="detail-label">SEND SAMPLE TELEMETRY</div><div class="sample-command">${escapeHtml(telemetryCommand(device))}</div><div class="detail-actions"><button class="small-button primary-mini" data-copy="${escapeHtml(telemetryCommand(device))}">Copy curl command</button></div></div>
        <div class="detail-block"><div class="detail-label">DEVICE ATTRIBUTES</div><div class="detail-label">CLIENT</div>${attributeRows("client")}<div class="detail-label" style="margin-top:13px">SERVER</div>${attributeRows("server")}
          <form class="attribute-form" data-id="${escapeHtml(device.id)}"><input name="key" placeholder="Attribute key" required><input name="value" placeholder="JSON value" required><select name="scope"><option value="server">Server</option><option value="client">Client</option></select><button class="small-button primary-mini">Save</button></form>
        </div>
        <div><div class="detail-label">LATEST TELEMETRY</div>${readings}</div>
      </div>`;
    if (!elements.detailsDialog.open) elements.detailsDialog.showModal();
  }

  document.getElementById("open-create").addEventListener("click", () => elements.createDialog.showModal());
  document.getElementById("refresh-devices").addEventListener("click", refresh);
  elements.createForm.addEventListener("submit", async event => {
    event.preventDefault();
    elements.createError.textContent = "";
    const form = new FormData(elements.createForm);
    try {
      await request("/api/devices", {
        method: "POST",
        body: JSON.stringify({ name: form.get("name"), type: form.get("type") })
      });
      elements.createForm.reset();
      elements.createForm.elements.type.value = "default";
      elements.createDialog.close();
      toast("Device created");
      await refresh();
    } catch (error) {
      elements.createError.textContent = error.message;
    }
  });

  document.addEventListener("click", async event => {
    const button = event.target.closest("button");
    if (!button) return;
    if (button.dataset.copy) {
      copy(button.dataset.copy);
      return;
    }
    if (!button.dataset.action) return;
    const device = devices.find(candidate => candidate.id === button.dataset.id);
    if (!device) return;
    if (button.dataset.action === "sample") {
      try {
        const sample = { temperature: 22.4, humidity: 48.2 };
        await request(`/api/v1/${encodeURIComponent(device.token)}/telemetry`, { method: "POST", body: JSON.stringify(sample) });
        toast("Sample telemetry sent");
        await refresh();
      } catch (error) {
        toast(error.message);
      }
    }
    if (button.dataset.action === "details") {
      try {
        await showDetails(device);
      } catch (error) {
        toast(error.message);
      }
    }
  });

  document.addEventListener("submit", async event => {
    const form = event.target.closest(".attribute-form");
    if (!form) return;
    event.preventDefault();
    const fields = new FormData(form);
    let value;
    try {
      value = JSON.parse(fields.get("value"));
    } catch {
      toast("Enter a valid JSON attribute value");
      return;
    }
    try {
      await request(`/api/devices/${encodeURIComponent(form.dataset.id)}/attributes/${fields.get("scope")}`, {
        method: "PUT",
        body: JSON.stringify({ [fields.get("key")]: value })
      });
      toast("Attribute saved");
      const device = devices.find(candidate => candidate.id === form.dataset.id);
      if (device) await showDetails(device);
    } catch (error) {
      toast(error.message);
    }
  });

  elements.apiAddress.textContent = apiBase;
  refresh();
  refreshTimer = setInterval(refresh, 5000);
  window.addEventListener("beforeunload", () => clearInterval(refreshTimer));
})();
