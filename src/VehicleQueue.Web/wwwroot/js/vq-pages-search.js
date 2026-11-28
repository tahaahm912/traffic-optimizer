'use strict';

/* ===================== Find a vehicle: hash table lookup by ID, and linear search with filters ===================== */
Pages.search = async (root) => {
  const params = new URLSearchParams((location.hash.split('?')[1]) || '');
  const startId = params.get('id') || '';
  const s = await api('/state');
  const typeOptions = VEHICLE_TYPES.map((t) => `<option>${t}</option>`).join('');

  root.innerHTML = pageHead('Find a vehicle', 'Every vehicle ID is kept in a hash table, so one vehicle is found straight away. The filters below use a sequential (linear) search instead, which looks at the vehicles one by one.') + `
    <div class="card"><h2>Find by vehicle ID (hash table)</h2>
      <div class="row"><label>Vehicle ID<input id="fs-id" type="text" value="${esc(startId)}" placeholder="for example V-0012"></label>
        <button id="fs-go" class="primary">Find</button><span class="muted">Waiting vehicles and the last ${s.settings.departedCapacity} that left can be found.</span></div>
      <div id="fs-out" style="margin-top:.8rem"></div></div>
    <div class="card"><h2>Search with filters (linear search)</h2>
      <div class="row">
        <label>ID contains<input id="ff-q" type="text" placeholder="e.g. AMB or 001"></label>
        <label>Type<select id="ff-type"><option value="">Any type</option>${typeOptions}</select></label>
        <label>Road<select id="ff-road"><option value="0">Any road</option>${roadOptions(s.roads)}</select></label>
        <label>Lane<select id="ff-lane"><option value="">Both lanes</option><option value="Main">Main lane</option><option value="Emergency">Emergency lane</option></select></label>
        <label>Status<select id="ff-status"><option value="Waiting">Waiting</option><option value="Passed">Passed junction</option><option value="Removed">Removed</option><option value="Departed">Left (passed or removed)</option><option value="All">All</option></select></label>
        <label>Waited at least (s)<input id="ff-wait" type="number" min="0" value="0"></label>
        <button id="ff-go" class="primary">Search</button></div>
      <div id="ff-out" style="margin-top:.8rem"></div></div>
    <div class="grid g2">
      <div class="card"><h2>Recently left the queues</h2><div id="dp-out"></div></div>
      <div class="card"><h2>The hash table</h2><div id="ht-out"></div></div>
    </div>`;

  let highlight = { bucket: -1, key: '' };

  const showLookup = async () => {
    const id = $('#fs-id').value.trim();
    const out = $('#fs-out');
    if (!id) { out.innerHTML = '<p class="muted">Type a vehicle ID.</p>'; return; }
    let r;
    try { r = await api('/vehicles/' + encodeURIComponent(id)); } catch (e) { out.innerHTML = `<div class="err-box">${esc(e.message)}</div>`; return; }
    highlight = { bucket: r.bucket, key: r.key };
    const how = `<div class="compare">
        <div><div class="k">Hash table</div><div class="big">${r.probes} ${r.probes === 1 ? 'comparison' : 'comparisons'}</div>
          <div class="hint">hash("${esc(r.key)}") = ${r.hashCode}, and ${r.hashCode} mod ${r.buckets} = bucket <b>${r.bucket}</b>. That bucket's chain holds ${r.chainLength} key${r.chainLength === 1 ? '' : 's'}.</div></div>
        <div><div class="k">Linear search, for comparison</div><div class="big">${r.linearComparisons} ${r.linearComparisons === 1 ? 'comparison' : 'comparisons'}</div>
          <div class="hint">Checking the ${r.searched} known vehicles one by one, from the first queue onwards${r.found ? '' : ' (all of them, because the ID is not there)'}.</div></div></div>`;
    if (!r.found) {
      out.innerHTML = `<div class="err-box">No vehicle with the ID <b>${esc(r.key)}</b>. It never existed, or it left long enough ago to be forgotten.</div>${how}`;
      await showBuckets(r.bucket);
      return;
    }
    const v = r.vehicle;
    const where = v.status === 'Waiting'
      ? `Number <b>${v.position}</b> of ${v.queueLength} in the ${v.lane === 'Emergency' ? 'emergency lane' : 'main-lane queue'} (${v.ahead} ahead of it)`
      : `Left at ${esc((v.departed || '').slice(11))}`;
    out.innerHTML = `<div class="grid g2"><div>
        <h3>${typeIcon(v.type)} ${esc(v.vehicleId)} ${statusBadge(v.status)} ${v.emergency ? '<span class="badge b-bad">EMERGENCY</span>' : ''}</h3>
        <dl class="kv"><dt>Type</dt><dd>${typeLabel(v.type)}</dd><dt>Road</dt><dd>${roadName(s.roads, v.roadId)}</dd><dt>Lane</dt><dd>${esc(laneName(v.lane))}</dd>
          <dt>Place</dt><dd>${where}</dd><dt>Waiting time</dt><dd>${v.wait}s</dd><dt>Arrived</dt><dd>${esc(v.arrival)}</dd>
          <dt>Made</dt><dd>${v.generated ? 'by the generator' : 'by hand'}</dd></dl>
        ${v.status === 'Waiting' ? `<div class="row"><button id="fs-edit">Change type or road</button><button id="fs-rem" class="danger">Remove from queue</button></div>` : ''}
      </div><div><h3>Movement track</h3><ol class="track">${v.track.map((t) => `<li>${esc(t.action)}<small>${esc(t.time.slice(11))}, ${roadName(s.roads, t.roadId)}, ${esc(laneName(t.lane))}</small></li>`).join('')}</ol></div></div>${how}`;
    const eb = $('#fs-edit');
    if (eb) eb.onclick = async () => {
      const st = await api('/state');
      const body = await editVehicleBox(v, st.roads);
      if (body && (body.type || body.roadId)) act(() => api('/vehicles/' + encodeURIComponent(v.vehicleId), { method: 'PUT', body }), refreshAll);
    };
    const rb = $('#fs-rem');
    if (rb) rb.onclick = async () => { if (await confirmBox('Remove vehicle?', `Take ${v.vehicleId} out of its queue?`, 'Remove', true)) act(() => api('/vehicles/' + encodeURIComponent(v.vehicleId), { method: 'DELETE' }), refreshAll); };
    await showBuckets(r.bucket);
  };

  const showFilter = async () => {
    const q = new URLSearchParams({
      q: $('#ff-q').value.trim(), type: $('#ff-type').value, road: $('#ff-road').value, lane: $('#ff-lane').value,
      status: $('#ff-status').value, minWait: String(parseInt($('#ff-wait').value, 10) || 0),
    });
    const out = $('#ff-out');
    try {
      const r = await api('/vehicles?' + q.toString());
      out.innerHTML = `<p class="hint">Looked at ${r.examined} vehicles and made ${r.comparisons} comparisons. ${r.count} match${r.count === 1 ? 'es' : ''}.</p>` +
        (r.count ? table(['Vehicle ID', 'Type', 'Road', 'Lane', 'Status', 'Place', 'Waited'], r.vehicles.slice(0, 200).map((x) => [
          vehicleLink(x.vehicleId), typeLabel(x.type), roadName(s.roads, x.roadId), esc(laneName(x.lane)), statusBadge(x.status), x.position || '-', x.wait + 's']), { num: [5, 6] }) : '<p class="muted">No vehicles match.</p>') +
        (r.count > 200 ? '<p class="hint">Showing the first 200.</p>' : '');
    } catch (e) { out.innerHTML = `<div class="err-box">${esc(e.message)}</div>`; }
  };

  const showDeparted = async () => {
    const r = await api('/departed?n=12');
    $('#dp-out').innerHTML = `<p class="hint">Kept in a ${esc(r.listType.toLowerCase())} used as a ring: ${r.total} of at most ${r.capacity}. When it is full, the oldest is forgotten (and taken out of the hash table).</p>` +
      (r.vehicles.length ? table(['Vehicle ID', 'Type', 'Road', 'Status', 'Waited', 'Left'], r.vehicles.map((x) => [vehicleLink(x.vehicleId), typeLabel(x.type), roadName(s.roads, x.roadId), statusBadge(x.status), x.wait + 's', esc((x.departed || '').slice(11))]), { num: [4] }) : '<p class="muted">No vehicle has left yet.</p>');
  };

  let bucketFrom = 0;
  const showBuckets = async (focus) => {
    if (focus !== undefined && focus >= 0) bucketFrom = Math.max(0, focus - (focus % 24));
    const r = await api(`/hashtable?from=${bucketFrom}&count=24`);
    const st = r.stats;
    $('#ht-out').innerHTML = `<dl class="kv"><dt>Vehicle IDs stored</dt><dd>${st.entries} (${st.waiting} waiting, ${st.departed} that left)</dd>
        <dt>Buckets</dt><dd>${st.buckets} (a prime number), ${st.usedBuckets} in use</dd>
        <dt>Load factor</dt><dd>${st.loadFactor} (grows at ${st.maxLoadFactor}; grown ${st.resizes} time${st.resizes === 1 ? '' : 's'})</dd>
        <dt>Longest chain</dt><dd>${st.longestChain}</dd></dl>
      <div class="row"><button id="ht-prev" class="small" ${bucketFrom === 0 ? 'disabled' : ''}>Previous</button>
        <span class="muted">Buckets ${bucketFrom} to ${Math.min(st.buckets, bucketFrom + 24) - 1}</span>
        <button id="ht-next" class="small" ${bucketFrom + 24 >= st.buckets ? 'disabled' : ''}>Next</button></div>
      <div class="buckets">${r.buckets.map((b) => `<div class="bucket${b.index === highlight.bucket ? ' hit' : ''}"><b>${b.index}</b>${b.keys.length ? b.keys.map((k) => `<span class="k${k === highlight.key ? ' hit' : ''}">${esc(k)}</span>`).join('&rarr;') : '<span class="muted">empty</span>'}</div>`).join('')}</div>`;
    $('#ht-prev').onclick = () => { bucketFrom = Math.max(0, bucketFrom - 24); showBuckets(); };
    $('#ht-next').onclick = () => { bucketFrom += 24; showBuckets(); };
  };

  const refreshAll = async () => { await Promise.all([showDeparted(), showFilter()]); if ($('#fs-id').value.trim()) await showLookup(); else await showBuckets(); };

  $('#fs-go').onclick = showLookup;
  $('#fs-id').onkeydown = (e) => { if (e.key === 'Enter') showLookup(); };
  $('#ff-go').onclick = showFilter;
  await Promise.all([showDeparted(), showFilter()]);
  if (startId) await showLookup(); else await showBuckets();
};
