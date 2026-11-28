'use strict';

/* ===================== Vehicle queues ===================== */
Pages.queues = async (root, params = {}) => {
  const road = params.road || 0, lane = params.lane || '', vtype = params.type || '';
  const [s, q, v] = await Promise.all([api('/state'), api('/queues?limit=1'), api(`/vehicles?road=${road}&lane=${encodeURIComponent(lane)}&type=${encodeURIComponent(vtype)}`)]);
  root.innerHTML = pageHead('Vehicle queues', 'Every vehicle waiting on a road, in the doubly linked list that holds them. The queue of a road and lane is its vehicles read from the head of the list, so the first one in line is the first to leave.') + `
    <div class="grid g4" style="margin-bottom:1rem">
      <div class="stat"><div class="k">Vehicles waiting</div><div class="v">${s.totals.queued}</div><div class="s">${s.totals.generated} generated, ${s.totals.manual} added by hand</div></div>
      <div class="stat"><div class="k">Average wait</div><div class="v">${fmt(s.totals.avgWait, 0)}s</div><div class="s">across the roads</div></div>
      <div class="stat"><div class="k">Congestion</div><div class="v">${s.totals.high} high</div><div class="s">${s.totals.medium} medium, ${s.totals.low} low</div></div>
      <div class="stat"><div class="k">Queue capacity</div><div class="v">${s.settings.queueCapacity}</div><div class="s">per road, main lane</div></div>
    </div>
    <div class="card"><h2>Roads</h2>${table(['Road', 'Main lane', 'Load', 'Level', 'Avg wait', 'Longest wait', 'Emergency lane', ''], s.roads.map((r) => [
      `R${r.id} ${esc(r.name)}`, `${r.vehicles} of ${r.threshold}`, loadBar(r.loadPercent, r.level), badge(r.level), r.wait + 's', r.maxWait + 's', r.emergencyQueue || '-',
      `<button class="small" data-rel="${r.id}" ${r.vehicles ? '' : 'disabled'}>Release front</button>`]), { num: [1, 4, 5, 6] })}</div>
    <div class="card"><h2>Vehicle types waiting</h2>${barList(s.types.map((t) => ({ label: t.type, value: t.count, cls: 't-' + t.type })))}</div>
    <div class="card"><h2>Add a vehicle</h2><p class="hint">Choose the road and the lane. Only emergency vehicles can use the emergency lane, and they must. The queue holds at most ${s.settings.queueCapacity} vehicles per road.</p>
      ${vehicleForm('qv', s.roads)}</div>
    <div class="card"><h2>${esc(v.type)}: ${v.count} of ${v.total} vehicle${v.total === 1 ? '' : 's'} shown</h2>
      <div class="row"><label>Road<select id="fr"><option value="0">All roads</option>${roadOptions(s.roads, road)}</select></label>
        <label>Lane<select id="fl"><option value="">Both lanes</option><option value="Main" ${lane === 'Main' ? 'selected' : ''}>Main lane</option><option value="Emergency" ${lane === 'Emergency' ? 'selected' : ''}>Emergency lane</option></select></label>
        <label>Type<select id="ft"><option value="">Any type</option>${VEHICLE_TYPES.map((t) => `<option ${t === vtype ? 'selected' : ''}>${t}</option>`).join('')}</select></label>
        <button id="fg" class="primary">Apply filter</button><span class="badge ${v.valid ? 'b-ok' : 'b-bad'}">${v.valid ? 'all links correct' : 'LINKS BROKEN'}</span></div>
      ${v.count ? table(['Place', 'Vehicle ID', 'Type', 'Road', 'Lane', 'Waiting', 'Arrived', 'How', ''], v.vehicles.slice(0, 300).map((x) => [
        x.position, vehicleLink(x.vehicleId), typeLabel(x.type), `R${x.roadId}`, x.emergency ? '<span class="badge b-bad">EMERGENCY</span>' : 'Main', x.wait + 's', esc(x.arrival.slice(11)), x.generated ? 'generated' : 'by hand',
        `<button class="small" data-e="${esc(x.vehicleId)}">Edit</button> <button class="small danger" data-d="${esc(x.vehicleId)}">Remove</button>`]), { num: [0, 5] }) : '<p class="muted">No vehicles match.</p>'}
      ${v.count > 300 ? `<p class="hint">Showing the first 300. Use the filter to narrow the list.</p>` : ''}</div>`;
  const reload = () => Pages.queues(root, { road: +$('#fr').value, lane: $('#fl').value, type: $('#ft').value });
  wireVehicleForm('qv');
  $('#qv-go').onclick = () => act(() => api('/vehicles', { method: 'POST', body: readVehicleForm('qv') }), reload);
  $('#fg').onclick = reload;
  $$('[data-rel]').forEach((b) => b.onclick = () => act(() => api(`/queues/${b.dataset.rel}/release`, { method: 'POST', body: { lane: 'Main', count: 1 } }), reload));
  $$('[data-e]').forEach((b) => b.onclick = async () => {
    const veh = v.vehicles.find((x) => x.vehicleId === b.dataset.e);
    const body = veh ? await editVehicleBox(veh, s.roads) : null;
    if (body && (body.type || body.roadId)) act(() => api('/vehicles/' + encodeURIComponent(veh.vehicleId), { method: 'PUT', body }), reload);
  });
  $$('[data-d]').forEach((b) => b.onclick = async () => { if (await confirmBox('Remove vehicle?', `Take ${b.dataset.d} out of its queue?`, 'Remove', true)) act(() => api('/vehicles/' + encodeURIComponent(b.dataset.d), { method: 'DELETE' }), reload); });
};

/* ===================== Vehicle generation ===================== */
Pages.generate = async (root, info) => {
  const s = await api('/state');
  const st = s.settings;
  root.innerHTML = pageHead('Vehicle generation', 'Vehicles arrive and leave on their own. One step is one round of arrivals at the back of every queue and departures from the front. Waiting time grows for everyone still in line.') + `
    <div class="card"><h2>Run the generator</h2>
      <div class="row"><label>Steps<input id="g-steps" type="number" min="1" max="50" value="1"></label><button id="g-run" class="primary">Run steps</button>
        <span class="muted">Step ${s.step} so far</span></div>
      ${info ? `<p class="hint" style="margin-top:.6rem">${esc(info)}</p>` : ''}
      <p class="hint" style="margin-top:.6rem">Each step, every road gets 0 to ${st.maxArrivals} arrivals and loses 0 to ${st.maxDepartures} vehicles from the front (plus 1 more per 20 s of green). Everyone still waiting adds ${st.stepSeconds} s. A full queue (${st.queueCapacity}) turns arrivals away.</p></div>
    <div class="grid g2">
      <div class="card"><h2>Generate vehicles now</h2><div class="row"><label>Road<select id="n-road"><option value="0">All roads</option>${roadOptions(s.roads)}</select></label>
        <label>How many<input id="n-count" type="number" min="1" max="500" value="5"></label><button id="n-go">Generate</button></div>
        <p class="hint" style="margin-top:.5rem">Joins the back of the main-lane queue. Generated vehicles are cars, bikes, trucks and buses, never ambulances.</p></div>
      <div class="card"><h2>Seed</h2><div class="row"><label>Seed<input id="d-seed" type="number" min="0" value="${st.seed}"></label><button id="d-go">Set seed</button></div>
        <p class="hint" style="margin-top:.5rem">The same seed from the same starting queues gives the same steps.</p></div>
    </div>
    <div class="card"><h2>Generator settings</h2><div class="row">
      <label>Max arrivals per road per step<input id="l-a" type="number" min="0" max="1000" value="${st.maxArrivals}"></label>
      <label>Max departures per road per step<input id="l-d" type="number" min="0" max="1000" value="${st.maxDepartures}"></label>
      <label>Seconds per step<input id="l-s" type="number" min="1" max="600" value="${st.stepSeconds}"></label>
      <label>Queue capacity<input id="l-c" type="number" min="1" max="1000" value="${st.queueCapacity}"></label>
      <button id="l-go">Save</button></div></div>
    <div class="card"><h2>Queue length now</h2>${barList(s.roads.map((r) => ({ label: `R${r.id} ${r.name}`, value: r.vehicles, cls: r.level, text: `${r.vehicles} (${r.wait}s)` })))}
      <div class="row" style="margin-top:.8rem"><button id="x-reset" class="danger">Reset to the sample data</button></div></div>`;
  const reload = (r) => Pages.generate(root, r && r.message);
  $('#g-run').onclick = () => act(() => api('/sim/step', { method: 'POST', body: { steps: parseInt($('#g-steps').value, 10) || 1 } }), reload);
  $('#n-go').onclick = () => act(() => api('/sim/generate', { method: 'POST', body: { roadId: +$('#n-road').value, count: parseInt($('#n-count').value, 10) || 1 } }), reload);
  $('#d-go').onclick = () => act(() => api('/sim/seed', { method: 'POST', body: { seed: parseInt($('#d-seed').value, 10) || 0 } }), reload);
  $('#l-go').onclick = () => act(() => api('/sim/limits', { method: 'POST', body: { maxArrivals: parseInt($('#l-a').value, 10), maxDepartures: parseInt($('#l-d').value, 10), stepSeconds: parseInt($('#l-s').value, 10), queueCapacity: parseInt($('#l-c').value, 10) } }), reload);
  $('#x-reset').onclick = async () => { if (await confirmBox('Reset to the sample data?', 'All queues, the history and the step counter go back to the starting sample.', 'Reset', true)) act(() => api('/sim/reset', { method: 'POST' }), reload); };
};

/* ===================== History (circular doubly linked list used as a ring) ===================== */
Pages.history = async (root, params = {}) => {
  const s = await api('/state');
  const road = params.road || 0, n = params.n || 50;
  const h = await api(`/history?road=${road}&n=${n}`);
  root.innerHTML = pageHead('Event history', `Stored in a ${esc(h.listType.toLowerCase())} used as a ring. New events join at the tail. When the limit of ${h.capacity} is reached the oldest event leaves from the head.`,
    `<button id="ca" class="danger" ${h.total ? '' : 'disabled'}>Clear all</button>`) + `
    <div class="card"><div class="row"><label>Road<select id="fr"><option value="0">All roads and system events</option>${roadOptions(s.roads, road)}</select></label>
      <label>Show latest<input id="fn" type="number" min="1" max="500" value="${n}"></label><button id="fg" class="primary">Apply filter</button><span class="muted">${h.total} event${h.total === 1 ? '' : 's'} stored</span></div></div>
    <div class="card">${h.events.length ? table(['#', 'Time', 'Road', 'Type', 'What happened', ''], h.events.map((e) => [e.position, esc(e.time), e.roadId || '-', esc(e.kind), esc(e.message), `<button class="small danger" data-p="${e.position}">Delete</button>`]), { num: [0] }) : '<p class="muted">No events match.</p>'}</div>`;
  const reload = () => Pages.history(root, { road: +$('#fr').value, n: parseInt($('#fn').value, 10) || 50 });
  $('#fg').onclick = reload;
  $('#ca').onclick = async () => { if (await confirmBox('Clear all history?', `This deletes all ${h.total} stored events.`, 'Clear all', true)) act(() => api('/history', { method: 'DELETE' }), () => Pages.history(root, {})); };
  $$('[data-p]').forEach((b) => b.onclick = async () => { if (await confirmBox('Delete event?', `Delete event number ${b.dataset.p}?`, 'Delete', true)) act(() => api('/history/' + b.dataset.p, { method: 'DELETE' }), () => Pages.history(root, { road, n })); });
};
