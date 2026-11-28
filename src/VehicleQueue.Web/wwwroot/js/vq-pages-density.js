'use strict';

/* ===================== Traffic density monitoring =====================
   Every number here is calculated by the C# server from the real queues (vehicle counts, density, queue length, waiting time,
   congestion level). The charts come from the snapshots the server keeps in a circular linked list (one per simulation step). */

const DENSITY_METRICS = {
  vehicles: { label: 'Vehicles waiting', unit: 'vehicles' },
  occupancy: { label: 'Density as percent of threshold', unit: '%' },
  densityPerKm: { label: 'Density (vehicles per km)', unit: 'vehicles/km' },
  queueLengthM: { label: 'Queue length (metres)', unit: 'm' },
  avgWait: { label: 'Average waiting time (seconds)', unit: 's' },
  maxWait: { label: 'Longest waiting time (seconds)', unit: 's' },
};

Pages.density = async (root, params = {}) => {
  stopLive();
  const metric = DENSITY_METRICS[params.metric] ? params.metric : 'avgWait';
  const [d, h, s] = await Promise.all([api('/density'), api('/density/history?n=60'), api('/state')]);

  const dataHtml = (d) => {
    const byRoad = (id) => d.roads.find((r) => r.roadId === id);
    const T = d.totals;
    const hot = d.congested;
    return `
    <div class="grid g4" style="margin-bottom:1rem">
      <div class="stat"><div class="k">Vehicles waiting</div><div class="v">${T.vehicles}</div><div class="s">${T.high} high, ${T.medium} medium, ${T.low} low roads</div></div>
      <div class="stat"><div class="k">Congested roads</div><div class="v">${hot.length}</div><div class="s">${hot.length ? esc(hot.map((r) => r.name).join(', ')) : 'no road is HIGH'}</div></div>
      <div class="stat"><div class="k">Longest queue</div><div class="v">${fmt(T.longestQueueM, 0)} m</div><div class="s">${T.longestQueueRoad ? esc(T.longestQueueRoad) : 'no queue'}</div></div>
      <div class="stat"><div class="k">Average waiting time</div><div class="v">${T.avgWait} s</div><div class="s">${T.longWaiters} vehicle${T.longWaiters === 1 ? '' : 's'} waiting over ${d.rules.longWaitSeconds} s</div></div>
    </div>

    <div class="card"><h2>Road density, queues and waiting times</h2>
      <p class="hint">Density is the number of vehicles in a road's main-lane queue, shown as vehicles per kilometre of road and as a percent of the road's threshold. Queue length is the road space the queued vehicles take up (vehicle length plus a ${d.rules.gapMeters} m gap).</p>
      ${table(['Road', 'Vehicles', 'Density', 'Per km', 'Queue (vehicles)', 'Queue length', 'Avg wait', 'Longest wait', `Over ${d.rules.longWaitSeconds} s`, 'Level'], d.roads.map((r) => [
        `R${r.roadId} ${esc(r.name)}`, `${r.vehicles} of ${r.threshold}`, `<div style="min-width:110px">${loadBar(r.occupancy, r.level)}<small class="muted">${r.occupancy}%</small></div>`, fmt(r.densityPerKm, 1),
        r.queueVehicles, `${fmt(r.queueLengthM, 0)} m <small class="muted">(${fmt(r.queueFillPercent, 0)}% of road)</small>`, r.avgWait + ' s', r.maxWait + ' s', r.longWaiters, badge(r.level)]), { num: [1, 3, 4, 5, 6, 7, 8] })}</div>

    <div class="card"><h2>Vehicle counts by type</h2>
      ${table(['Road', 'Cars', 'Bikes', 'Buses', 'Trucks', 'Main lane total', 'Emergency lane'], d.roads.map((r) => [
        `R${r.roadId} ${esc(r.name)}`, r.types.cars, r.types.bikes, r.types.buses, r.types.trucks, `<b>${r.vehicles}</b>`, r.emergency || '-']), { num: [1, 2, 3, 4, 5, 6] })}</div>

    <div class="grid g2">
      <div class="card"><h2>Congested roads</h2>
        <p class="hint">Roads classified HIGH, most crowded first.</p>
        ${hot.length ? table(['Rank', 'Road', 'Density', 'Queue', 'Longest wait'], hot.map((r, i) => [i + 1, `<b>${esc(r.name)}</b>`, `${r.occupancy}%`, `${fmt(r.queueLengthM, 0)} m`, r.maxWait + ' s']), { num: [0, 2, 3, 4] }) : '<p class="muted">No road is classified HIGH right now.</p>'}
        <h3 style="margin-top:1rem">Classification</h3>
        <div class="stack" role="img" aria-label="Roads by level">${['LOW', 'MEDIUM', 'HIGH'].map((l) => { const n = d.roads.filter((r) => r.level === l).length; return n ? `<span style="width:${(n / d.roads.length) * 100}%;background:${LEVEL_COLOR[l]}" title="${l}: ${n}"></span>` : ''; }).join('')}</div>
        <div class="legend"><span><i style="background:var(--low)"></i>LOW ${T.low}</span><span><i style="background:var(--med)"></i>MEDIUM ${T.medium}</span><span><i style="background:var(--high)"></i>HIGH ${T.high}</span></div>
        <p class="hint" style="margin-top:.4rem">LOW is below ${d.rules.lowBelow}% of the threshold, MEDIUM is ${d.rules.lowBelow}% up to ${d.rules.highFrom}%, HIGH is ${d.rules.highFrom}% or more.</p></div>
      <div class="card"><h2>Roads ranked by density</h2>
        ${barList(d.ranking.map((k) => { const r = byRoad(k.roadId); return { label: `${k.rank}. ${r.name}`, value: r.occupancy, cls: r.level, text: `${r.occupancy}% ${r.level}` }; }))}
        <h3 style="margin-top:1rem">Average waiting time</h3>
        ${barList(d.roads.map((r) => ({ label: r.name, value: r.avgWait, cls: r.level, text: r.avgWait + ' s' })))}</div>
    </div>`;
  };

  // ---------- trends from the saved snapshots ----------
  const trend = () => {
    const snaps = h.snapshots;
    if (snaps.length < 2) return '<p class="muted">Run the generator for a few steps to build up a history. Each step saves one snapshot.</p>';
    const every = Math.ceil(snaps.length / 10);
    const labels = snaps.map((sn, i) => (i % every === 0 || i === snaps.length - 1 ? 'step ' + sn.step : ''));
    const series = d.roads.map((r) => ({ name: r.name, values: snaps.map((sn) => { const x = sn.roads.find((q) => q.roadId === r.roadId); return x ? x[metric] : 0; }) }));
    return lineChart(series, labels);
  };

  root.innerHTML = pageHead('Traffic density', 'Monitor vehicle counts, density, queue lengths and waiting times on every road, and see which roads are congested. Each road is classified LOW, MEDIUM or HIGH.',
    `<label style="display:flex;flex-direction:column;gap:.2rem;font-size:13px;color:var(--muted)">Steps<input id="dn-steps" type="number" min="1" max="50" value="1"></label><button id="dn-run" class="primary">Run steps</button><a class="btn" href="#/live">Live junction</a>`) + `
    <p class="hint" id="dn-info" role="status">${params.info ? esc(params.info) : `Step ${d.step}. ${d.snapshots} snapshot${d.snapshots === 1 ? '' : 's'} saved.`}</p>
    <div id="dn-live">${dataHtml(d)}</div>

    <div class="card"><h2>Trends</h2>
      <div class="row"><label>Show<select id="dn-metric">${Object.keys(DENSITY_METRICS).map((k) => `<option value="${k}" ${k === metric ? 'selected' : ''}>${esc(DENSITY_METRICS[k].label)}</option>`).join('')}</select></label>
        <button id="dn-snap">Take a snapshot now</button>
        <label>Snapshots kept<input id="dn-cap" type="number" min="1" max="500" value="${h.capacity}"></label><button id="dn-capgo">Save</button>
        <button id="dn-clear" class="danger" ${h.total ? '' : 'disabled'}>Clear history</button><span class="muted">${h.total} stored</span></div>
      <div style="margin-top:.6rem">${trend()}</div>
      <p class="hint">Kept in a ${esc(h.listType.toLowerCase())} used as a ring. The newest snapshot joins at the tail and the oldest leaves from the head when the limit is reached.</p></div>

    <div class="card"><h2>Road settings</h2>
      <p class="hint">The threshold is the vehicle count that counts as 100% for a road. The length is used for vehicles per kilometre and to compare a queue with the road. Changing either recalculates the congestion levels everywhere.</p>
      <div class="scroll"><table><thead><tr><th>Road</th><th>Threshold (vehicles)</th><th>Length (m)</th><th></th></tr></thead><tbody>
        ${s.roads.map((r) => `<tr><td>R${r.id} ${esc(r.name)}</td><td><input type="number" id="dt-${r.id}" min="1" max="1000" value="${r.threshold}"></td><td><input type="number" id="dl-${r.id}" min="50" max="5000" value="${r.lengthMeters}"></td><td><button class="small" data-road="${r.id}">Save</button></td></tr>`).join('')}</tbody></table></div></div>`;

  const reload = (r, m) => Pages.density(root, { metric: m || $('#dn-metric').value, info: r && r.message });
  $('#dn-run').onclick = () => act(() => api('/sim/step', { method: 'POST', body: { steps: parseInt($('#dn-steps').value, 10) || 1 } }), reload);
  $('#dn-metric').onchange = () => Pages.density(root, { metric: $('#dn-metric').value });
  $('#dn-snap').onclick = () => act(() => api('/density/snapshot', { method: 'POST' }), reload);
  $('#dn-capgo').onclick = () => act(() => api('/density/history/capacity', { method: 'POST', body: { capacity: parseInt($('#dn-cap').value, 10) } }), reload);
  $('#dn-clear').onclick = async () => { if (await confirmBox('Clear the density history?', `This deletes all ${h.total} saved snapshots. A fresh one is taken straight away.`, 'Clear', true)) act(() => api('/density/history', { method: 'DELETE' }), reload); };
  $$('[data-road]').forEach((b) => b.onclick = () => act(() => api('/density/roads/' + b.dataset.road, { method: 'POST', body: { threshold: parseInt($('#dt-' + b.dataset.road).value, 10), lengthMeters: parseInt($('#dl-' + b.dataset.road).value, 10) } }), reload));

  // keep the numbers fresh while the page is open (only the numbers: forms and inputs are left alone)
  let busy = false;
  const timer = setInterval(async () => {
    if (busy || document.hidden || !$('#dn-live')) return;
    busy = true;
    try { const fresh = await api('/density'); if ($('#dn-live')) $('#dn-live').innerHTML = dataHtml(fresh); } catch { /* the next refresh tries again */ }
    busy = false;
  }, 3000);
  LiveCtl = { stop() { clearInterval(timer); } };
};
