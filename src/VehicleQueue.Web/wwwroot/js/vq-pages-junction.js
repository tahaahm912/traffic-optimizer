'use strict';

/* Live junction with the vehicle queues. The junction picture, its signals, the car movement and the ambulance priority are
   the same as in the Traffic Flow Optimizer project (junction-sim.js and junction-view.js are copied unchanged).
   What is new here is the vehicle side: automatic generation, adding a vehicle by hand, lanes and the queue lists.
   Counts, queues and waiting times come from the server.
   The junction clock itself lives in vq-runtime.js and is shared by all pages, so the speed, the signal phase and the cars are
   still the same when you come back to this page. */

Pages.live = async (root) => {
  stopLive();
  await Runtime.ready();
  const [s0, q0] = await Promise.all([api('/state'), api('/queues?limit=8')]);
  const reduced = Runtime.reduced;
  Runtime.sync(s0);
  Runtime.setQueueTypes(q0.queues);
  let mapping = Runtime.mapping;      // which road stands on which arm (N, E, S, W), kept by the shared runtime

  root.innerHTML = pageHead('Live traffic: four-way junction', 'Cars, bikes, buses and trucks are generated, queue up at red, cross on green and keep left. Lights take turns clockwise, each for its road\'s green time. An ambulance gets a green light straight away.',
    '<a class="btn" href="#/queues">Vehicle queues</a><a class="btn" href="#/generate">Vehicle generation</a>') + `
    <div class="card"><div class="row">
      <button id="lv-play" class="primary">${Runtime.prefs.running ? 'Pause' : 'Play'}</button>
      <label>Animation speed<select id="lv-speed"><option value="1">1x (real seconds)</option><option value="2">2x</option><option value="4">4x</option><option value="8">8x</option></select></label>
      <label class="check"><input id="lv-auto" type="checkbox"> Generate vehicles automatically</label>
      <label>Every<select id="lv-every"><option value="3">3 s</option><option value="5">5 s</option><option value="10">10 s</option></select></label>
      <button id="lv-step">Generate one step now</button>
    </div><p id="lv-status" class="hint" role="status" style="margin:.6rem 0 0"></p>
    ${reduced && !Runtime.prefs.running ? '<p class="hint">Your system asks for reduced motion, so the animation starts paused. Press Play to start it.</p>' : ''}</div>
    <div class="jgrid">
      <div class="card"><div class="chart"><canvas id="lv-canvas" role="img" aria-label="Animated four-way junction"></canvas></div></div>
      <div>
        <div class="card"><h2>Add a vehicle</h2><p class="hint">Put a vehicle in a road's queue by hand. Ordinary vehicles use the main lane. Emergency vehicles use the emergency lane in the centre, so the ambulance drives past the queue and its road gets a green light.</p>
          <div id="lv-form">${vehicleForm('lv', s0.roads, mapping[0])}</div></div>
        <div class="card"><h2>Emergency vehicle</h2><p class="hint">Sends an ambulance down one approach. It adds a real emergency vehicle to that road's emergency lane. The road that was green first goes yellow, then the crossing is cleared (about 2 to 3 seconds).</p>
          <div class="row" id="lv-amb"></div><div id="lv-emerg" style="margin-top:.6rem"></div></div>
        <div class="card"><h2>Vehicles on the road</h2><p class="hint">The vehicles drawn on each arm are the real vehicles at the front of that road's queue, in order, each drawn as its type.</p>
          <div class="vlegend">${VEHICLE_TYPES.map((t) => `<span class="vl t-${t}">${typeIcon(t)}${t}</span>`).join('')}</div>
          <div id="lv-mix" style="margin-top:.6rem"></div></div>
        <div class="card"><h2>Roads at this junction</h2><div class="row" id="lv-arms"></div><p class="hint" style="margin-top:.5rem">Pick which road stands on each arm. The junction cycle is the sum of its four green times.</p></div>
      </div>
    </div>
    <div class="card"><h2>Vehicle queues at this junction</h2><p class="hint">First in, first out. The vehicle at the front of a queue has waited longest. Hover a chip for details.</p><div id="lv-queues" class="qgrid"></div></div>
    <div class="card"><h2>Signals right now</h2><div id="lv-table"></div>
      <div class="legend"><span>One vehicle drawn is about 1/6 of a road's threshold.</span><span>Cars keep to the left, as on Pakistani roads.</span><span>Bikes are small, buses and trucks are long, the white ambulance = emergency vehicle.</span></div>
      <p class="hint" style="margin-top:.5rem">The picture is a model: road length, car size and speed are for show. Real: each road's queue, waiting times, level and green time, plus the emergency rule. The lights run on a clock in your browser, so a light change is not written to the history.</p></div>`;

  const S = 2 * JunctionSim.ARM_LEN;
  const canvas = $('#lv-canvas');
  const ctx = canvas.getContext ? canvas.getContext('2d') : null;
  const dpr = Math.min(2, window.devicePixelRatio || 1);
  canvas.width = Math.round(S * dpr); canvas.height = Math.round(S * dpr);
  canvas.style.aspectRatio = '1 / 1';
  if (ctx && ctx.setTransform) ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

  const sim = Runtime.sim;
  let th = liveTheme(), stopped = false, timerAuto = 0, timerTable = 0, timerPoll = 0, offFrame = null, offEvents = null;
  let roadsNow = s0.roads, lastState = s0, queuesNow = q0.queues;
  const handled = Runtime.handled;   // emergency vehicle ids that already have an ambulance on screen
  const paint = () => { if (ctx) drawJunction(ctx, sim, S, sim.clock, th); };
  const roadById = (id) => roadsNow.find((r) => r.id === id) || null;
  const applyArms = () => Runtime.applyArms();
  const armOfRoad = (roadId) => Runtime.armOfRoad(roadId);
  // an ambulance can only enter when the last one has moved off the entrance (same rule as JunctionSim.dispatchAmbulance)
  const ambulanceRoom = (arm) => { const l = arm.amb[arm.amb.length - 1]; return !(l && l.x - l.len < -JunctionSim.ARM_LEN + 60); };

  const buildControls = () => {
    $('#lv-arms').innerHTML = [0, 1, 2, 3].map((i) => `<label>${JN.NAMES[i]} arm<select data-arm="${i}"><option value="">(closed)</option>${roadOptions(roadsNow, mapping[i])}</select></label>`).join('');
    $$('[data-arm]').forEach((sel) => sel.onchange = () => {
      const i = +sel.dataset.arm, id = sel.value === '' ? null : +sel.value;
      Runtime.setArm(i, id);                                             // a swap, so a road is never on two arms
      mapping = Runtime.mapping;
      buildControls(); buildTable(); renderQueues(); paint();
    });
    $('#lv-amb').innerHTML = [0, 1, 2, 3].map((i) => `<button data-amb="${i}" ${sim.arms[i].road ? '' : 'disabled'}>Send from the ${JN.NAMES[i].toLowerCase()}</button>`).join('');
    $$('[data-amb]').forEach((b) => b.onclick = () => sendAmbulance(+b.dataset.amb));
  };

  const buildTable = () => {
    $('#lv-table').innerHTML = `<div class="scroll"><table><thead><tr><th>Arm</th><th>Road</th><th class="num">Queued</th><th class="num">Avg wait</th><th>Level</th><th class="num">Vehicles drawn</th><th class="num">Green time</th><th>Signal</th><th class="num">Green in</th></tr></thead><tbody>
      ${sim.arms.map((a, i) => a.road ? `<tr><td>${JN.NAMES[i]}</td><td>${esc(a.road.name)}</td><td class="num">${a.road.vehicles} / ${a.road.threshold}</td><td class="num">${a.road.wait}s</td><td>${badge(a.road.level)}</td><td class="num" data-c="${i}"></td><td class="num">${a.road.green}s</td><td data-s="${i}"></td><td class="num" data-n="${i}"></td></tr>` : `<tr><td>${JN.NAMES[i]}</td><td colspan="8" class="muted">closed</td></tr>`).join('')}</tbody></table></div>`;
  };
  const tableLive = () => {
    sim.arms.forEach((a, i) => {
      const c = $(`[data-c="${i}"]`); if (!c || !a.road) return;
      const lt = sim.light(i), emg = sim.preemptArm === i && lt === 'green';
      c.textContent = sim.visibleCars(a);
      $(`[data-s="${i}"]`).innerHTML = emg ? '<span class="badge b-bad">EMERGENCY GREEN</span>' : sim.isHeld(i) ? '<span class="badge b-ok">GREEN, HELD</span>' : `<span class="badge ${lt === 'green' ? 'b-ok' : lt === 'yellow' ? 'b-warn' : 'b-bad'}">${lt.toUpperCase()}</span>`;
      const w = lt === 'green' || lt === 'yellow' ? 0 : sim.secondsUntilGreen(i);
      $(`[data-n="${i}"]`).textContent = lt === 'green' || lt === 'yellow' ? 'now' : (w === null ? (sim.holdActive() ? 'manual hold' : 'after ambulance') : Math.ceil(w) + 's');
    });
    canvas.setAttribute('aria-label', 'Animated four-way junction. ' + sim.arms.map((a, i) => a.road ? `${JN.NAMES[i]}, ${a.road.name}: ${a.road.vehicles} vehicles, ${a.road.level}, light ${sim.light(i)}` : `${JN.NAMES[i]} closed`).join('. '));
  };

  // the four queue panels: main lane and emergency lane of each road on an arm
  const renderQueues = () => {
    $('#lv-queues').innerHTML = sim.arms.map((a, i) => {
      if (!a.road) return `<div class="qbox"><h3>${JN.NAMES[i]}: closed</h3><p class="muted">No road on this arm.</p></div>`;
      const q = queuesNow.find((x) => x.roadId === a.road.id);
      const rd = roadById(a.road.id) || a.road;
      const main = q ? q.main : [], emg = q ? q.emergency : [];
      const more = q && q.mainCount > main.length ? `<span class="muted">+${q.mainCount - main.length} more</span>` : '';
      return `<div class="qbox"><h3>${JN.NAMES[i]}: ${esc(a.road.name)} ${badge(rd.level)}</h3>
        <p class="hint">${q ? q.mainCount : 0} in the main lane, longest wait ${rd.maxWait}s, average ${rd.wait}s</p>
        <div class="chips"><span class="lane">Main lane, front first</span>${main.length ? main.map(chip).join('') + more : '<span class="muted">empty</span>'}</div>
        <div class="chips"><span class="lane">Emergency lane</span>${emg.length ? emg.map(chip).join('') : '<span class="muted">empty</span>'}</div>
        <div class="row" style="margin-top:.5rem"><button class="small" data-rel="${a.road.id}" ${q && q.mainCount ? '' : 'disabled'}>Release front vehicle</button><button class="small" data-gen="${a.road.id}">Generate 5 here</button></div></div>`;
    }).join('');
    $$('[data-rel]').forEach((b) => b.onclick = () => act(() => api(`/queues/${b.dataset.rel}/release`, { method: 'POST', body: { lane: 'Main', count: 1 } }), refresh));
    $$('[data-gen]').forEach((b) => b.onclick = () => act(() => api('/sim/generate', { method: 'POST', body: { roadId: +b.dataset.gen, count: 5 } }), refresh));
  };

  // how many of each vehicle type are waiting on the junction right now
  const renderMix = () => {
    const el = $('#lv-mix'); if (!el || !lastState.types) return;
    el.innerHTML = barList(lastState.types.map((t) => ({ label: t.type, value: t.count, cls: 't-' + t.type })));
  };

  const status = (extra) => {
    const st = lastState;
    $('#lv-status').textContent = `Simulation step ${st.step}. ${st.totals.queued} vehicles waiting in ${st.count} queues.` + (extra ? ' ' + extra : '');
    const em = st.emergency;
    $('#lv-emerg').innerHTML = em ? `<div class="err-box"><b>Emergency priority:</b> ${esc(em.road)} is held green for ${esc(em.vehicleId)} (since ${esc(em.since)}).${armOfRoad(em.roadId) < 0 ? ' That road is not on this junction.' : ''} <button id="lv-clear" class="small">Clear emergency</button></div>` : '';
    const cb = $('#lv-clear'); if (cb) cb.onclick = () => act(() => api('/emergency/clear', { method: 'POST' }), refresh);
  };

  const refresh = async () => {
    const [st, q] = await Promise.all([api('/state'), api('/queues?limit=8')]);
    if (stopped) return;
    lastState = st; roadsNow = st.roads; queuesNow = q.queues;
    const before = mapping.join(',');
    Runtime.sync(st);                              // roads, control mode, and an ambulance added somewhere else (Vehicle queues page)
    Runtime.setQueueTypes(q.queues);
    mapping = Runtime.mapping;
    if (mapping.join(',') !== before) buildControls();
    buildTable(); renderQueues(); renderMix();
    status(); paint();
  };

  /** Add a vehicle by hand. An emergency vehicle also sends an ambulance down its approach. */
  const addVehicle = async (body) => {
    const emergency = body.emergency || body.type === 'Ambulance';
    const arm = emergency ? armOfRoad(body.roadId) : -1;
    if (arm >= 0 && !ambulanceRoom(sim.arms[arm])) { toast('An ambulance is still entering that road. Try again in a moment.', 'err'); return; }
    if (emergency && !body.vehicleId) body = { ...body, vehicleId: 'AMB-' + (Date.now() % 100000) };
    if (emergency) handled[body.vehicleId] = true;
    try {
      const r = await api('/vehicles', { method: 'POST', body });
      toast(r.message);
      if (arm >= 0) { sim.dispatchAmbulance(arm); status(`Ambulance detected on ${sim.arms[arm].road.name}.`); }
      await refresh();
    } catch (e) { if (emergency) delete handled[body.vehicleId]; toast(e.message, 'err'); }
  };
  const sendAmbulance = (i) => { const arm = sim.arms[i]; if (arm.road) addVehicle({ vehicleId: '', type: 'Ambulance', roadId: arm.road.id, lane: 'Emergency', wait: 0, emergency: true, where: 'back' }); };

  offEvents = Runtime.subscribe((ev) => {
    if (stopped) return;
    if (ev.type === 'preempt' && sim.arms[ev.arm] && sim.arms[ev.arm].road) status(`Priority: ${sim.arms[ev.arm].road.name} turns green for the ambulance.`);
    if (ev.type === 'emergency-cleared') refresh().catch(() => {});
  });

  wireVehicleForm('lv');
  $('#lv-go').onclick = () => addVehicle(readVehicleForm('lv'));
  $('#lv-speed').value = String(Runtime.prefs.speed);       // the speed you chose last time, also after visiting other pages
  $('#lv-every').value = String(Runtime.prefs.every);
  $('#lv-auto').checked = Runtime.prefs.auto;
  applyArms(); buildControls(); buildTable(); renderQueues(); renderMix(); tableLive(); status(); paint();

  offFrame = Runtime.onFrame(() => { if (!stopped) paint(); });
  timerTable = setInterval(() => { if (!stopped) tableLive(); }, 250);
  timerPoll = setInterval(() => { if (!stopped && !document.hidden) refresh().catch(() => {}); }, 3000);

  $('#lv-play').onclick = () => { Runtime.setRunning(!Runtime.prefs.running); $('#lv-play').textContent = Runtime.prefs.running ? 'Pause' : 'Play'; };
  $('#lv-speed').onchange = () => Runtime.setSpeed(+$('#lv-speed').value);
  $('#lv-step').onclick = () => act(() => api('/sim/step', { method: 'POST', body: { steps: 1 } }), refresh);
  const setAuto = () => {
    clearInterval(timerAuto); timerAuto = 0;
    if ($('#lv-auto').checked) timerAuto = setInterval(async () => {
      if (stopped || document.hidden) return;
      try { await api('/sim/step', { method: 'POST', body: { steps: 1 } }); await refresh(); } catch (e) { toast(e.message, 'err'); $('#lv-auto').checked = false; Runtime.setAuto(false); setAuto(); }
    }, (+$('#lv-every').value) * 1000);
  };
  $('#lv-auto').onchange = () => { Runtime.setAuto($('#lv-auto').checked); setAuto(); };
  $('#lv-every').onchange = () => { Runtime.setEvery(+$('#lv-every').value); setAuto(); };
  setAuto();                                                // automatic generation was on when you left: it carries on
  const mq = window.matchMedia ? window.matchMedia('(prefers-color-scheme: dark)') : null;
  const onTheme = () => { th = liveTheme(); paint(); };
  if (mq && mq.addEventListener) mq.addEventListener('change', onTheme);

  LiveCtl = {
    sim,
    stop() { stopped = true; if (offFrame) offFrame(); if (offEvents) offEvents(); clearInterval(timerAuto); clearInterval(timerTable); clearInterval(timerPoll); if (mq && mq.removeEventListener) mq.removeEventListener('change', onTheme); },
  };
};
