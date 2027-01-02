namespace Fineage.QaBots.Panel.Host;

public static class QaPanelUi
{
    public static string BuildHtml(bool loopbackAuthOptional) =>
        HtmlTemplate.Replace("__LOOPBACK_AUTH_OPTIONAL__", loopbackAuthOptional ? "true" : "false");

    const string HtmlTemplate = """
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>Fineage QA Panel</title>
  <style>
    :root { --bg:#0f1115; --card:#171a21; --text:#e8eaed; --muted:#9aa0a6; --accent:#6ea8fe; --ok:#3ddc97; --warn:#ffc857; --err:#ff6b6b; --border:#2a2f3a; }
    * { box-sizing:border-box; }
    body { margin:0; font-family:system-ui,sans-serif; background:var(--bg); color:var(--text); }
    header { padding:1rem 1.25rem; border-bottom:1px solid var(--border); display:flex; gap:1rem; align-items:center; flex-wrap:wrap; }
    h1 { font-size:1.1rem; margin:0; font-weight:600; }
    main { padding:1rem 1.25rem 2rem; display:grid; gap:1rem; }
    .bar { display:flex; gap:.75rem; flex-wrap:wrap; }
    .pill { background:var(--card); border:1px solid var(--border); border-radius:999px; padding:.35rem .75rem; font-size:.85rem; color:var(--muted); }
    .pill strong { color:var(--text); }
    .grid { display:grid; grid-template-columns:2fr 1fr; gap:1rem; }
    @media (max-width: 960px) { .grid { grid-template-columns:1fr; } }
    .card { background:var(--card); border:1px solid var(--border); border-radius:10px; padding:1rem; }
    table { width:100%; border-collapse:collapse; font-size:.9rem; }
    th,td { text-align:left; padding:.45rem .35rem; border-bottom:1px solid var(--border); vertical-align:top; }
  button { background:#253044; color:var(--text); border:1px solid var(--border); border-radius:6px; padding:.3rem .55rem; cursor:pointer; }
    button:hover { border-color:var(--accent); }
    input,select { width:100%; background:#10131a; color:var(--text); border:1px solid var(--border); border-radius:6px; padding:.45rem .55rem; }
    label { display:block; font-size:.8rem; color:var(--muted); margin:.55rem 0 .2rem; }
    .status-running { color:var(--ok); }
    .status-error,.status-reconnecting { color:var(--warn); }
    .status-stopped { color:var(--muted); }
    #login { max-width:420px; margin:4rem auto; }
    pre { white-space:pre-wrap; font-size:.75rem; color:var(--muted); max-height:220px; overflow:auto; }
    .row-actions { display:flex; gap:.35rem; flex-wrap:wrap; }
    .tabs { display:flex; gap:.5rem; margin-bottom:.75rem; flex-wrap:wrap; }
    .tab { background:transparent; border:1px solid var(--border); color:var(--muted); }
    .tab.active { color:var(--text); border-color:var(--accent); }
    #stuckMapSvg { width:100%; max-height:420px; background:#10131a; border:1px solid var(--border); border-radius:8px; }
    .hotspot-dot { fill:#ff6b6b; opacity:.75; cursor:pointer; }
    .hotspot-dot:hover { opacity:1; stroke:#fff; stroke-width:1; }
    #stuckTooltip { position:fixed; display:none; pointer-events:none; background:#000; border:1px solid var(--border); padding:.35rem .5rem; font-size:.75rem; border-radius:6px; z-index:20; max-width:280px; }
    #stuckHotspotTable th { cursor:pointer; user-select:none; }
  </style>
</head>
<body>
  <div id="login" class="card">
    <h1>QA Panel</h1>
    <p style="color:var(--muted)">Enter panel token (<code>FINEAGE_QA_PANEL_TOKEN</code>).</p>
    <label>Token</label>
    <input id="tokenInput" type="password" autocomplete="current-password" />
    <p id="loginError" style="color:var(--err);display:none"></p>
    <div style="margin-top:.75rem"><button id="loginBtn">Open dashboard</button></div>
  </div>
  <div id="app" style="display:none">
    <header>
      <h1>Fineage QA Bots</h1>
      <div id="summaryBar" class="bar"></div>
      <div class="bar" style="margin-left:auto">
        <button id="startAll">Start all</button>
        <button id="stopAll">Stop all</button>
        <button id="emergencyStop" style="border-color:var(--err)">Emergency stop</button>
        <button id="emergencyReset" style="border-color:var(--ok)">Reset emergency stop</button>
      </div>
    </header>
    <main>
      <div class="grid">
        <section class="card">
          <h2 style="margin-top:0;font-size:1rem">Bots</h2>
          <table>
            <thead><tr><th>Bot</th><th>Status</th><th>Character</th><th>Lvl</th><th>Pos</th><th>K/D</th><th></th></tr></thead>
            <tbody id="botRows"></tbody>
          </table>
          <div id="drawer" style="margin-top:1rem;display:none">
            <h3 id="drawerTitle" style="margin:.2rem 0"></h3>
            <pre id="drawerLogs"></pre>
            <pre id="drawerAnomalies"></pre>
          </div>
        </section>
        <section class="card">
          <h2 style="margin-top:0;font-size:1rem">AI supervisor</h2>
          <label>Mode</label>
          <select id="supMode">
            <option value="Disabled">Disabled</option>
            <option value="StuckAndLifeReview">Stuck + life review (offline)</option>
            <option value="Active">Active (HTTP supervisor)</option>
          </select>
          <label>Provider base URL</label>
          <input id="supUrl" />
          <button type="button" id="presetDeepSeek" style="margin-top:.35rem">DeepSeek preset</button>
          <label>Model</label>
          <input id="supModel" />
          <label>Max calls / hour</label>
          <input id="supCalls" type="number" min="1" />
          <label>Max tokens / hour (0 = unlimited)</label>
          <input id="supTokens" type="number" min="0" />
          <label>API key</label>
          <input id="apiKey" type="password" placeholder="paste to save (never echoed)" />
          <div class="row-actions" style="margin-top:.5rem">
            <button id="saveKey">Save key</button>
            <button id="clearKey">Clear key</button>
          </div>
          <p id="keyHint" style="color:var(--muted);font-size:.85rem"></p>
          <button id="saveSup" style="margin-top:.75rem">Apply supervisor settings</button>
        </section>
        <section class="card">
          <h2 style="margin-top:0;font-size:1rem">LLM director</h2>
          <label>Mode</label>
          <select id="dirMode">
            <option value="Disabled">Disabled</option>
            <option value="Offline">Offline (null goals)</option>
            <option value="Active">Active (HTTP director)</option>
          </select>
          <label>Provider base URL</label>
          <input id="dirUrl" />
          <button type="button" id="presetOpenRouter" style="margin-top:.35rem">OpenRouter preset</button>
          <label>Model</label>
          <input id="dirModel" />
          <label>Max calls / hour</label>
          <input id="dirCallsHour" type="number" min="1" />
          <label>Max tokens / hour (0 = unlimited)</label>
          <input id="dirTokensHour" type="number" min="0" />
          <label>Max calls / day</label>
          <input id="dirCallsDay" type="number" min="1" />
          <label>Max tokens / day (0 = unlimited)</label>
          <input id="dirTokensDay" type="number" min="0" />
          <label>Director API key</label>
          <input id="directorApiKey" type="password" placeholder="paste to save (host from provider URL above)" />
          <div class="row-actions" style="margin-top:.35rem">
            <button id="saveDirectorKey">Save director key</button>
            <button id="clearDirectorKey">Clear director keys</button>
          </div>
          <p id="directorKeyHint" style="color:var(--muted);font-size:.85rem"></p>
          <button id="saveDir" style="margin-top:.75rem">Apply director settings</button>
        </section>
      </div>
      <section class="card">
        <h2 style="margin-top:0;font-size:1rem">Recent supervisor decisions</h2>
        <pre id="decisions"></pre>
      </section>
      <section class="card">
        <h2 style="margin-top:0;font-size:1rem">Life reviews</h2>
        <pre id="reviews"></pre>
      </section>
      <section class="card" id="stuckMapSection">
        <div style="display:flex;align-items:center;gap:.75rem;flex-wrap:wrap">
          <h2 style="margin:0;font-size:1rem">Stuck map</h2>
          <div class="bar" id="stuckSummaryBar"></div>
          <button id="stuckClear" type="button" style="margin-left:auto">Clear hotspots</button>
        </div>
        <p style="color:var(--muted);font-size:.85rem;margin:.35rem 0 .75rem">Aggregated navigation stuck events (world X/Y). Hover dots for tile, counts, and recovery.</p>
        <svg id="stuckMapSvg" viewBox="0 0 800 400" role="img" aria-label="Stuck hotspot map"></svg>
        <div id="stuckTooltip"></div>
        <table id="stuckHotspotTable" style="margin-top:1rem">
          <thead><tr>
            <th data-sort="tile">Tile</th>
            <th data-sort="coords">Coords</th>
            <th data-sort="count">Count</th>
            <th data-sort="topReason">Top reason</th>
            <th data-sort="recoveryRate">Recovery %</th>
            <th data-sort="lastSeenUtc">Last seen</th>
          </tr></thead>
          <tbody id="stuckHotspotRows"></tbody>
        </table>
      </section>
    </main>
  </div>
<script>
const loopbackAuthOptional = __LOOPBACK_AUTH_OPTIONAL__;
const params = new URLSearchParams(location.search);
let token = params.get('token') || sessionStorage.getItem('qaPanelToken') || '';
if (params.has('token')) {
  params.delete('token');
  const qs = params.toString();
  history.replaceState(null, '', location.pathname + (qs ? '?' + qs : '') + location.hash);
}
const $ = (id) => document.getElementById(id);
const loginError = $('loginError');
function authHeaders() {
  const h = { 'Content-Type': 'application/json' };
  if (token) h['Authorization'] = 'Bearer ' + token;
  return h;
}
const supDraft = { dirty: false };
const dirDraft = { dirty: false };
let stuckHotspotRows = [];
let stuckSort = { key: 'count', asc: false };
function markSupDirty() { supDraft.dirty = true; }
function markDirDirty() { dirDraft.dirty = true; }
function fmtPct(v) { return (v * 100).toFixed(0) + '%'; }
function renderStuckMap(payload) {
  const sum = payload.summary || {};
  $('stuckSummaryBar').innerHTML = [
    ['stuck events', sum.totalStuckEvents ?? 0],
    ['recovery', fmtPct(sum.recoveryRate ?? 0)],
    ['top tile', (sum.topTiles && sum.topTiles[0]) ? sum.topTiles[0].tile : '—']
  ].map(([k,v]) => `<span class="pill">${k}: <strong>${v}</strong></span>`).join('');
  stuckHotspotRows = payload.hotspots || [];
  sortStuckRows();
  drawStuckSvg(stuckHotspotRows);
}
function sortStuckRows() {
  const key = stuckSort.key;
  const mul = stuckSort.asc ? 1 : -1;
  stuckHotspotRows = [...stuckHotspotRows].sort((a,b) => {
    const av = a[key]; const bv = b[key];
    if (key === 'coords') {
      const as = `${a.centroidX},${a.centroidY},${a.centroidZ}`;
      const bs = `${b.centroidX},${b.centroidY},${b.centroidZ}`;
      return as.localeCompare(bs) * mul;
    }
    if (key === 'recoveryRate' || key === 'count') return ((av||0) - (bv||0)) * mul;
    return String(av||'').localeCompare(String(bv||'')) * mul;
  });
  $('stuckHotspotRows').innerHTML = stuckHotspotRows.map(h => `<tr>
    <td>${h.tile}</td>
    <td>(${h.centroidX}, ${h.centroidY}, ${h.centroidZ})</td>
    <td>${h.count}</td>
    <td>${h.topReason}</td>
    <td>${fmtPct(h.recoveryRate ?? 0)}</td>
    <td>${h.lastSeenUtc ? new Date(h.lastSeenUtc).toLocaleString() : ''}</td>
  </tr>`).join('');
}
function drawStuckSvg(rows) {
  const svg = $('stuckMapSvg');
  if (!rows.length) { svg.innerHTML = '<text x="24" y="40" fill="#9aa0a6" font-size="14">No stuck hotspots in window</text>'; return; }
  const xs = rows.map(r => r.centroidX), ys = rows.map(r => r.centroidY);
  const minX = Math.min(...xs), maxX = Math.max(...xs);
  const minY = Math.min(...ys), maxY = Math.max(...ys);
  const pad = 40;
  const w = 800 - pad * 2, h = 400 - pad * 2;
  const spanX = Math.max(1, maxX - minX), spanY = Math.max(1, maxY - minY);
  const maxCount = Math.max(1, ...rows.map(r => r.count));
  const dots = rows.map(r => {
    const px = pad + ((r.centroidX - minX) / spanX) * w;
    const py = pad + h - ((r.centroidY - minY) / spanY) * h;
    const rad = 6 + (r.count / maxCount) * 14;
    const tip = `tile ${r.tile}\\n(${r.centroidX}, ${r.centroidY}, ${r.centroidZ})\\ncount ${r.count}\\n${r.topReason}\\nrecovery ${fmtPct(r.recoveryRate)}`;
    return `<circle class="hotspot-dot" cx="${px.toFixed(1)}" cy="${py.toFixed(1)}" r="${rad.toFixed(1)}" data-tip="${tip.replace(/"/g,'&quot;')}"></circle>`;
  }).join('');
  svg.innerHTML = `${dots}<text x="${pad}" y="20" fill="#9aa0a6" font-size="12">X: ${minX}…${maxX}  Y: ${minY}…${maxY}</text>`;
}
document.body.addEventListener('mousemove', (ev) => {
  const dot = ev.target.closest('.hotspot-dot');
  const tip = $('stuckTooltip');
  if (!dot) { tip.style.display = 'none'; return; }
  tip.style.display = 'block';
  tip.style.left = (ev.clientX + 12) + 'px';
  tip.style.top = (ev.clientY + 12) + 'px';
  tip.innerHTML = (dot.getAttribute('data-tip') || '').replace(/\\n/g, '<br>');
});
$('stuckHotspotTable')?.addEventListener('click', (ev) => {
  const th = ev.target.closest('th[data-sort]');
  if (!th) return;
  const key = th.dataset.sort;
  if (stuckSort.key === key) stuckSort.asc = !stuckSort.asc;
  else { stuckSort.key = key; stuckSort.asc = key === 'tile' || key === 'coords' || key === 'topReason'; }
  sortStuckRows();
});
$('stuckClear').onclick = async () => {
  await api('/api/navigation/stuck-hotspots/clear', { method:'POST' });
  renderStuckMap({ summary: { totalStuckEvents: 0, recoveryRate: 0, topTiles: [] }, hotspots: [] });
};
['supMode','supUrl','supModel','supCalls','supTokens'].forEach(id => {
  const el = $(id); if (el) el.addEventListener('input', markSupDirty);
});
['dirMode','dirUrl','dirModel','dirCallsHour','dirTokensHour','dirCallsDay','dirTokensDay'].forEach(id => {
  const el = $(id); if (el) el.addEventListener('input', markDirDirty);
});
async function api(path, opts={}) {
  const res = await fetch(path, { ...opts, headers: { ...authHeaders(), ...(opts.headers||{}) } });
  if (res.status === 401) {
    sessionStorage.removeItem('qaPanelToken');
    token = '';
    $('login').style.display = 'block';
    $('app').style.display = 'none';
    showLoginError('Invalid or missing panel token. Set FINEAGE_QA_PANEL_TOKEN and try again.');
    throw new Error('401');
  }
  if (!res.ok) throw new Error(await res.text());
  return res.status === 204 ? null : res.json();
}
function showApp() { $('login').style.display='none'; $('app').style.display='block'; if (loginError) loginError.style.display='none'; }
function showLoginError(msg) { if (loginError) { loginError.textContent = msg; loginError.style.display='block'; } }
$('loginBtn').onclick = async () => {
  token = $('tokenInput').value.trim();
  sessionStorage.setItem('qaPanelToken', token);
  try { await api('/api/summary'); showApp(); tick(); }
  catch (e) { showLoginError('Invalid or missing panel token. Set FINEAGE_QA_PANEL_TOKEN and try again.'); }
};
if (token) { $('tokenInput').value = token; showApp(); }
else if (loopbackAuthOptional) showApp();
async function tick() {
  if (!token && !loopbackAuthOptional) return;
  try {
    const summary = await api('/api/summary');
    const bar = summary.summary;
    $('summaryBar').innerHTML = [
      ['online', bar.onlineBots], ['kills', bar.totalKills], ['anomalies', bar.totalAnomalies],
      ['sup calls/h', bar.supervisorCallsThisHour], ['sup tok/h', bar.supervisorTokensThisHour], ['sup', bar.supervisorMode],
      ['dir calls/h', bar.directorCallsThisHour], ['dir tok/d', bar.directorTokensToday], ['dir', bar.directorMode],
      ['estop', bar.emergencyStopEngaged ? 'ON' : 'off']
    ].map(([k,v]) => `<span class="pill">${k}: <strong>${v}</strong></span>`).join('');
    const bots = await api('/api/bots');
    $('botRows').innerHTML = bots.bots.map(b => `<tr>
      <td>${b.botId}</td>
      <td class="status-${(b.status||'').toLowerCase()}">${b.status}</td>
      <td>${b.characterName}<br><small>${b.account}</small></td>
      <td>${b.level}</td>
      <td><small>${b.zoneRegion}<br>(${b.x},${b.y},${b.z})</small></td>
      <td>${b.kills}/${b.deaths}<br><small>${b.adena ?? 0} adena</small></td>
      <td class="row-actions">
        <button data-act="start" data-id="${b.botId}">Start</button>
        <button data-act="stop" data-id="${b.botId}">Stop</button>
        <button data-act="restart" data-id="${b.botId}">Restart</button>
        <button data-act="detail" data-id="${b.botId}">Logs</button>
      </td></tr>`).join('');
    const sup = summary.supervisor;
    const dir = summary.director;
    if (!supDraft.dirty) {
      $('supMode').value = sup.panelMode;
      $('supUrl').value = sup.providerBaseUrl;
      $('supModel').value = sup.model;
      $('supCalls').value = sup.maxCallsPerHour;
      $('supTokens').value = sup.maxTokensPerHour;
    }
    if (!dirDraft.dirty && dir) {
      $('dirMode').value = dir.panelMode;
      $('dirUrl').value = dir.providerBaseUrl;
      $('dirModel').value = dir.model;
      $('dirCallsHour').value = dir.maxCallsPerHour;
      $('dirTokensHour').value = dir.maxTokensPerHour;
      $('dirCallsDay').value = dir.maxCallsPerDay;
      $('dirTokensDay').value = dir.maxTokensPerDay;
    }
    const sec = await api('/api/secrets');
    $('keyHint').textContent = sec.configured ? `Supervisor key configured (${sec.hint})` : 'No supervisor API key stored.';
    const dirUrl = $('dirUrl').value || '';
    $('directorKeyHint').textContent = dirUrl
      ? `Director keys are stored per provider host (current: ${new URL(dirUrl, location.origin).host}).`
      : 'Set provider URL first, then save a director API key for that host.';
    const decisions = await api('/api/feed/decisions');
    $('decisions').textContent = (decisions.items||[]).map(d => `[${d.at}] bot ${d.botId} ${d.classification}: ${d.summary}`).join('\n');
    const reviews = await api('/api/feed/life-reviews');
    $('reviews').textContent = (reviews.items||[]).map(r => `[${r.at}] bot ${r.botId} ${r.verdict}: ${r.summary}`).join('\n');
    const stuck = await api('/api/navigation/stuck-hotspots?sinceMinutes=1440&minCount=1&limit=200');
    renderStuckMap(stuck);
  } catch (e) {
    console.error(e);
    if (e.message && e.message.includes('401')) showLoginError('Session expired or invalid token.');
  }
  setTimeout(tick, 3000);
}
if (token || loopbackAuthOptional) tick();
document.body.addEventListener('click', async (ev) => {
  const btn = ev.target.closest('button[data-act]');
  if (!btn) return;
  const id = btn.dataset.id; const act = btn.dataset.act;
  if (act === 'detail') {
    const b = await api('/api/bots/' + id);
    $('drawer').style.display='block';
    $('drawerTitle').textContent = `Bot ${id} — ${b.characterName}`;
    $('drawerLogs').textContent = 'Logs:\n' + (b.logs||[]).map(l => `[${l.at}] ${l.level}: ${l.message}`).join('\n');
    $('drawerAnomalies').textContent = 'Anomalies:\n' + (b.anomalies||[]).map(a => `[${a.at}] ${a.code}: ${a.summary}`).join('\n');
    return;
  }
  await api(`/api/bots/${id}/${act}`, { method:'POST' });
});
$('startAll').onclick = () => api('/api/orchestrator/start-all', { method:'POST' });
$('stopAll').onclick = () => api('/api/orchestrator/stop-all', { method:'POST' });
$('emergencyStop').onclick = async () => {
  if (!confirm('Emergency stop halts all bots immediately and blocks new starts until you use Reset emergency stop. Continue?')) return;
  await api('/api/orchestrator/emergency-stop', { method:'POST' });
};
$('emergencyReset').onclick = async () => {
  if (!confirm('Reset emergency stop so bots can be started again?')) return;
  await api('/api/orchestrator/emergency-stop/reset', { method:'POST', body: JSON.stringify({ confirm: true }) });
};
$('presetDeepSeek').onclick = () => { $('supUrl').value = 'https://api.deepseek.com/v1'; $('supModel').value = 'deepseek-chat'; markSupDirty(); };
$('presetOpenRouter').onclick = () => { $('dirUrl').value = 'https://openrouter.ai/api/v1'; $('dirModel').value = 'deepseek/deepseek-v4.1-flash-1214'; markDirDirty(); };
$('saveSup').onclick = async () => {
  const body = {
    panelMode: $('supMode').value,
    providerBaseUrl: $('supUrl').value,
    model: $('supModel').value,
    maxCallsPerHour: Number($('supCalls').value),
    maxTokensPerHour: Number($('supTokens').value)
  };
  await api('/api/supervisor/settings', { method:'PUT', body: JSON.stringify(body) });
  supDraft.dirty = false;
};
$('saveDir').onclick = async () => {
  const body = {
    panelMode: $('dirMode').value,
    providerBaseUrl: $('dirUrl').value,
    model: $('dirModel').value,
    maxCallsPerHour: Number($('dirCallsHour').value),
    maxTokensPerHour: Number($('dirTokensHour').value),
    maxCallsPerDay: Number($('dirCallsDay').value),
    maxTokensPerDay: Number($('dirTokensDay').value)
  };
  await api('/api/director/settings', { method:'PUT', body: JSON.stringify(body) });
  dirDraft.dirty = false;
};
$('saveKey').onclick = async () => {
  const v = $('apiKey').value.trim(); if (!v) return;
  await api('/api/secrets/api-key', { method:'PUT', body: JSON.stringify({ apiKey: v }) });
  $('apiKey').value = '';
};
$('clearKey').onclick = () => api('/api/secrets/api-key', { method:'DELETE' });
$('saveDirectorKey').onclick = async () => {
  const v = $('directorApiKey').value.trim();
  const providerBaseUrl = $('dirUrl').value.trim();
  if (!v || !providerBaseUrl) return;
  await api('/api/secrets/director-api-key', { method:'PUT', body: JSON.stringify({ providerBaseUrl, apiKey: v }) });
  $('directorApiKey').value = '';
};
$('clearDirectorKey').onclick = () => api('/api/secrets/director-api-key', { method:'DELETE', body: JSON.stringify({}) });
</script>
</body>
</html>
""";
}