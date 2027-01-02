namespace Fineage.Zone.Admin;

static class AdminAntibotUi
{
    public const string PagePath = "/admin/antibot";

    public static string Html { get; } = """
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>Fineage antibot admin</title>
  <style>
    :root { font-family: system-ui, sans-serif; color: #e8e8ec; background: #12141a; }
    body { margin: 0; padding: 1.5rem; }
    h1 { font-size: 1.25rem; margin: 0 0 1rem; }
    .toolbar { display: flex; flex-wrap: wrap; gap: 0.5rem; margin-bottom: 1rem; align-items: end; }
    label { display: flex; flex-direction: column; font-size: 0.75rem; gap: 0.25rem; }
    input, button { padding: 0.4rem 0.6rem; border-radius: 6px; border: 1px solid #3a3f4d; background: #1c1f28; color: inherit; }
    button { cursor: pointer; }
    button.danger { background: #5a1f28; border-color: #9c3d4d; }
    table { width: 100%; border-collapse: collapse; font-size: 0.85rem; }
    th, td { border-bottom: 1px solid #2a2f3d; padding: 0.45rem 0.35rem; text-align: left; vertical-align: top; }
    .tag { display: inline-block; margin: 0.1rem; padding: 0.1rem 0.35rem; border-radius: 4px; background: #2d3550; font-size: 0.7rem; }
    .score { font-weight: 600; }
    .muted { color: #8b93a7; font-size: 0.75rem; }
    #status { min-height: 1.2rem; margin-top: 0.75rem; color: #9fd3ff; }
  </style>
</head>
<body>
  <h1>Antibot — flagged characters</h1>
  <div class="toolbar">
    <label>Admin token<input id="token" type="password" autocomplete="off" placeholder="Bearer token" /></label>
    <label>Min score<input id="minScore" type="number" min="0" max="100" value="40" /></label>
    <label>Search<input id="search" type="search" placeholder="account or character" /></label>
    <button id="load" type="button">Refresh</button>
  </div>
  <table>
    <thead>
      <tr>
        <th>Score</th>
        <th>Account / character</th>
        <th>Reasons</th>
        <th>Verification</th>
        <th>Session</th>
        <th>Actions</th>
      </tr>
    </thead>
    <tbody id="rows"></tbody>
  </table>
  <div id="status" class="muted"></div>
  <script>
  const tokenKey = 'fineage.antibot.adminToken';
  const tokenInput = document.getElementById('token');
  tokenInput.value = localStorage.getItem(tokenKey) || '';
  tokenInput.addEventListener('change', () => localStorage.setItem(tokenKey, tokenInput.value.trim()));

  function headers() {
    const t = tokenInput.value.trim();
    if (!t) throw new Error('Enter the admin HTTP token first.');
    return { 'Authorization': 'Bearer ' + t };
  }

  function setStatus(msg, isError) {
    const el = document.getElementById('status');
    el.textContent = msg || '';
    el.style.color = isError ? '#ff9aa8' : '#9fd3ff';
  }

  function badges(row) {
    const v = row.verification || {};
    const bits = [];
    if (v.economyFrozen) bits.push('<span class="tag">economy frozen</span>');
    if (v.reverifyRequired) bits.push('<span class="tag">reverify</span>');
    if (v.effectivelyVerified) bits.push('<span class="tag">verified</span>');
    if (!bits.length) bits.push('<span class="muted">unverified</span>');
    return bits.join(' ');
  }

  function reasonTags(reasons) {
    return (reasons || []).map(r => '<span class="tag" title="' + (r.label||'') + '">' + (r.id||'') + ' +' + (r.points||0) + '</span>').join('');
  }

  function actionButtons(account) {
    const enc = encodeURIComponent(account);
    return [
      '<button type="button" data-act="challenge" data-account="' + account + '">Challenge</button>',
      '<button type="button" data-act="freeze" data-account="' + account + '">Freeze economy</button>',
      '<button type="button" data-act="unfreeze" data-account="' + account + '">Unfreeze</button>',
      '<button type="button" class="danger" data-act="ban" data-account="' + account + '">Ban cascade</button>'
    ].join(' ');
  }

  async function api(path, options) {
    const response = await fetch(path, { ...options, headers: { ...headers(), ...(options && options.headers) } });
    if (response.status === 401 || response.status === 403) throw new Error('Unauthorized (check admin token).');
    if (!response.ok) throw new Error('Request failed: ' + response.status);
    return response;
  }

  async function loadRows() {
    setStatus('Loading…');
    const minScore = document.getElementById('minScore').value || '40';
    const search = document.getElementById('search').value.trim();
    const q = new URLSearchParams({ minScore, limit: '100' });
    if (search) q.set('search', search);
    const response = await api('/api/admin/antibot/flagged?' + q);
    const body = await response.json();
    const tbody = document.getElementById('rows');
    tbody.innerHTML = '';
    for (const row of (body.items || [])) {
      const tr = document.createElement('tr');
      const stats = row.sessionStats || {};
      tr.innerHTML =
        '<td class="score">' + row.score + '</td>' +
        '<td>' + row.account + '<div class="muted">' + row.characterName + ' #' + row.characterObjectId + '</div></td>' +
        '<td>' + reasonTags(row.reasons) + '</td>' +
        '<td>' + badges(row) + '</td>' +
        '<td class="muted">actions ' + (stats.recordedActionCount||0) + ', activeMs ' + (stats.continuousActiveMilliseconds||0) + '</td>' +
        '<td>' + actionButtons(row.account) + '</td>';
      tbody.appendChild(tr);
    }
    setStatus('Loaded ' + (body.items || []).length + ' rows.');
  }

  document.getElementById('load').addEventListener('click', () => loadRows().catch(e => setStatus(e.message, true)));

  document.getElementById('rows').addEventListener('click', async (ev) => {
    const btn = ev.target.closest('button[data-act]');
    if (!btn) return;
    const account = btn.getAttribute('data-account');
    const act = btn.getAttribute('data-act');
    try {
      if (act === 'challenge') {
        await api('/api/admin/antibot/' + encodeURIComponent(account) + '/challenge', { method: 'POST' });
        setStatus('Challenge sent to ' + account);
      } else if (act === 'freeze' || act === 'unfreeze') {
        const frozen = act === 'freeze';
        await api('/api/admin/antibot/' + encodeURIComponent(account) + '/freeze-economy', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ frozen })
        });
        setStatus((frozen ? 'Frozen' : 'Unfroze') + ' economy for ' + account);
      } else if (act === 'ban') {
        if (!confirm('Ban ' + account + ' and all linked telegram/phone accounts?')) return;
        const response = await api('/api/admin/antibot/' + encodeURIComponent(account) + '/ban-cascade', { method: 'POST' });
        const body = await response.json();
        setStatus('Banned: ' + (body.bannedAccounts || []).join(', '));
      }
      await loadRows();
    } catch (e) {
      setStatus(e.message, true);
    }
  });
  </script>
</body>
</html>
""";
}