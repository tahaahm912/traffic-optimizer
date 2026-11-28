'use strict';

/* ===================== Traffic signal management =====================
   The lamp colours on this page come from the shared junction clock (vq-runtime.js), the same one the Live junction page draws,
   so the two pages always agree. Timings, signal information, the control mode and the switch counts are kept by the C# server. */

Pages.signals = async (root, info) => {
  stopLive();
  await Runtime.ready();
  const [sg, st] = await Promise.all([api('/signals'), api('/state')]);
  Runtime.sync(st);
  const sim = Runtime.sim;
  const lim = sg.limits;
  const control = () => (Runtime.state && Runtime.state.control) || sg.control;

  // which arm each road is on, and the numbers that depend on the junction as it stands
  const arms = () => [0, 1, 2, 3].map((i) => ({ i, road: sim.arms[i].road }));
  const onJunction = arms().filter((a) => a.road);
  const cycle = onJunction.reduce((n, a) => n + a.road.green + lim.allRed, 0);
  const armName = (roadId) => { const k = Runtime.armOfRoad(roadId); return k < 0 ? null : JN.NAMES[k]; };
  const redOf = (green) => Math.max(0, cycle - green - lim.allRed);
  const modeText = () => { const c = control(); return c.mode !== 'Manual' ? 'Automatic' : c.holdRoadId === 0 ? 'Manual: all red' : 'Manual: green held'; };
  const modeSub = () => { const c = control(); return c.mode !== 'Manual' ? 'Fixed-time cycle, clockwise' : c.holdRoadId === 0 ? 'All signals held red' : `${esc(c.holdRoad || '')} held green`; };
  const totalSwitches = () => sg.signals.reduce((n, x) => n + x.switchCount, 0);

  root.innerHTML = pageHead('Traffic signals', 'Manage the signal of every road: set its fixed timing, control the red, yellow and green lamps, switch between signals and keep its information. The lamps below are the same ones that run on the Live junction page.',
    '<a class="btn" href="#/live">Live junction</a><a class="btn" href="#/density">Traffic density</a>') + `
    ${info ? `<p class="hint" role="status">${esc(info)}</p>` : ''}
    <div class="grid g4" style="margin-bottom:1rem">
      <div class="stat"><div class="k">Control mode</div><div class="v" id="sg-mode">${esc(modeText())}</div><div class="s" id="sg-mode-sub">${modeSub()}</div></div>
      <div class="stat"><div class="k">Green now</div><div class="v" id="sg-now">-</div><div class="s" id="sg-now-sub"></div></div>
      <div class="stat"><div class="k">Cycle length</div><div class="v">${cycle ? cycle + ' s' : 'n/a'}</div><div class="s">${onJunction.length} signal${onJunction.length === 1 ? '' : 's'} on the junction, ${lim.allRed} s all-red after each</div></div>
      <div class="stat"><div class="k">Signal switches</div><div class="v" id="sg-switches">${totalSwitches()}</div><div class="s">times a signal has turned green</div></div>
    </div>
    <div id="sg-warn"></div>

    <div class="card"><h2>Current signal states</h2>
      <p class="hint">One signal per road. Use the Red, Yellow and Green buttons to control a lamp: Green holds that signal green (the one that is green now goes through yellow and all-red first), Yellow ends the green that is showing and the cycle moves on, Red stops every signal until you return to automatic.</p>
      <div class="scroll"><table><thead><tr><th>Signal</th><th>Road</th><th>Arm</th><th>Lamps</th><th>State</th><th class="num">Time</th><th class="num">Green</th><th class="num">Yellow</th><th class="num">Red</th><th class="num">Switched</th><th>Last change</th><th>Set lamp</th></tr></thead>
        <tbody>${sg.signals.map((x) => {
          const on = Runtime.armOfRoad(x.roadId) >= 0;
          return `<tr data-row="${x.roadId}"><td><b>${esc(x.signalId)}</b></td><td>${esc(x.road)}</td><td>${on ? armName(x.roadId) : '<span class="muted">not on junction</span>'}</td>
            <td><span class="lamp" data-lamp="${x.roadId}"><i class="r"></i><i class="y"></i><i class="g"></i></span></td>
            <td data-state="${x.roadId}"></td><td class="num" data-time="${x.roadId}"></td>
            <td class="num">${x.green} s</td><td class="num">${x.yellow} s</td><td class="num">${on ? redOf(x.green) + ' s' : '-'}</td>
            <td class="num" data-count="${x.roadId}">${x.switchCount}</td><td class="mono" data-last="${x.roadId}">${esc(x.lastChange.slice(11))}</td>
            <td><div class="row" style="gap:.25rem"><button class="small danger" data-lamp-set="${x.roadId}" data-color="Red" ${on ? '' : 'disabled'}>Red</button><button class="small" data-lamp-set="${x.roadId}" data-color="Yellow" ${on ? '' : 'disabled'}>Yellow</button><button class="small primary" data-lamp-set="${x.roadId}" data-color="Green" ${on ? '' : 'disabled'}>Green</button></div></td></tr>`;
        }).join('')}</tbody></table></div>
      <p class="hint" style="margin-top:.5rem">Green is the whole go phase and the last part of it is yellow, so the Green column is the same number as on the Live junction page. Red is the rest of the cycle. A road that is not on one of the four arms has no lamp to show; put it on an arm on the Live junction page.</p></div>

    <div class="grid g2">
      <div class="card"><h2>Signal control and switching</h2>
        <p class="hint">Switching always goes through yellow and all-red, and waits until the crossing is empty. An ambulance still gets priority: a manual hold pauses while it passes and carries on afterwards.</p>
        <div class="row" style="margin-bottom:.6rem"><button id="sg-next">Switch to next signal</button>
          <label>Give the next green to<select id="sg-to">${sg.signals.map((x) => `<option value="${x.roadId}" ${Runtime.armOfRoad(x.roadId) >= 0 ? '' : 'disabled'}>${esc(x.signalId)} ${esc(x.road)}</option>`).join('')}</select></label>
          <button id="sg-switch">Switch</button></div>
        <div class="row"><button id="sg-red" class="danger">All red (stop all signals)</button><button id="sg-auto" class="primary">Return to automatic</button></div></div>
      <div class="card"><h2>Timing diagram</h2>
        <p class="hint">One cycle, left to right. Each row is a signal: green, then yellow, with red for the rest of the cycle.</p>
        ${onJunction.length ? `<div class="timing-wrap">${(() => {
          let at = 0;
          return onJunction.map((a) => {
            const g = a.road.green, y = Math.min(a.road.yellow || 2, g * 0.5), left = (at / cycle) * 100;
            at += g + lim.allRed;
            return `<div class="trow"><span class="tlabel">${JN.NAMES[a.i]}: ${esc(a.road.name)}</span><div class="tbar"><span class="seg g" style="left:${left}%;width:${((g - y) / cycle) * 100}%" title="Green ${g - y} s"></span><span class="seg y" style="left:${left + ((g - y) / cycle) * 100}%;width:${(y / cycle) * 100}%" title="Yellow ${y} s"></span></div></div>`;
          }).join('');
        })()}<div class="legend"><span><i style="background:var(--low)"></i>Green</span><span><i style="background:var(--med)"></i>Yellow</span><span><i style="background:var(--high-bg);border:1px solid var(--high)"></i>Red</span></div></div>` : '<p class="muted">No road is on the junction.</p>'}</div>
    </div>

    <div class="card"><h2>Fixed signal timings</h2>
      <p class="hint">Each signal runs a fixed green time every cycle. Green is between ${lim.minGreen} and ${lim.maxGreen} seconds, yellow between ${lim.minYellow} and ${lim.maxYellow} seconds and at most half of the green. The change takes effect at the next green.</p>
      <div class="scroll"><table><thead><tr><th>Signal</th><th>Road</th><th>Green time (s)</th><th>Yellow (s)</th><th class="num">Red (s)</th><th></th></tr></thead><tbody>
        ${sg.signals.map((x) => `<tr><td><b>${esc(x.signalId)}</b></td><td>${esc(x.road)}</td>
          <td><input type="number" id="tg-${x.roadId}" min="${lim.minGreen}" max="${lim.maxGreen}" value="${x.green}"></td>
          <td><input type="number" id="ty-${x.roadId}" min="${lim.minYellow}" max="${lim.maxYellow}" value="${x.yellow}"></td>
          <td class="num">${Runtime.armOfRoad(x.roadId) >= 0 ? redOf(x.green) : '-'}</td>
          <td><button class="small" data-save-timing="${x.roadId}">Save</button></td></tr>`).join('')}</tbody></table></div>
      <div class="row" style="margin-top:.8rem"><label>Same green for all (s)<input id="ta-g" type="number" min="${lim.minGreen}" max="${lim.maxGreen}" value="${sg.signals.length ? sg.signals[0].green : 20}"></label>
        <label>Same yellow for all (s)<input id="ta-y" type="number" min="${lim.minYellow}" max="${lim.maxYellow}" value="${sg.signals.length ? sg.signals[0].yellow : 2}"></label>
        <button id="ta-go">Apply to all signals</button></div></div>

    <div class="card"><h2>Signal information</h2>
      <div class="scroll"><table><thead><tr><th>Signal</th><th>Road</th><th>Location</th><th>Installed</th><th>Notes</th><th class="num">Switched</th><th></th></tr></thead><tbody>
        ${sg.signals.map((x) => `<tr><td><b>${esc(x.signalId)}</b></td><td>${esc(x.road)}</td><td>${esc(x.location)}</td><td>${esc(x.installed || '-')}</td><td>${esc(x.notes || '-')}</td><td class="num" data-count2="${x.roadId}">${x.switchCount}</td>
          <td><button class="small" data-edit="${x.roadId}">Edit</button></td></tr>`).join('')}</tbody></table></div>
      <h3 style="margin-top:1rem">Edit signal information</h3>
      <div class="row"><label>Signal<select id="si-road">${sg.signals.map((x) => `<option value="${x.roadId}">${esc(x.signalId)} ${esc(x.road)}</option>`).join('')}</select></label>
        <label>Location<input id="si-loc" type="text" maxlength="80" style="width:16rem"></label>
        <label>Installed<input id="si-date" type="date"></label>
        <label>Notes<input id="si-notes" type="text" maxlength="200" style="width:16rem"></label>
        <button id="si-save" class="primary">Save information</button></div></div>`;

  // ---------- live part: lamps, states, times (read from the shared junction clock) ----------
  const lampText = { green: 'GREEN', yellow: 'YELLOW', red: 'RED' };
  const tick = () => {
    sg.signals.forEach((x) => {
      const k = Runtime.armOfRoad(x.roadId);
      const lamp = $(`[data-lamp="${x.roadId}"]`), stateCell = $(`[data-state="${x.roadId}"]`), timeCell = $(`[data-time="${x.roadId}"]`);
      if (!lamp) return;
      if (k < 0) { lamp.className = 'lamp off'; stateCell.innerHTML = '<span class="badge b-info">OFF</span>'; timeCell.textContent = '-'; return; }
      const lt = sim.light(k), emg = sim.preemptArm === k && lt === 'green', held = sim.isHeld(k);
      lamp.className = 'lamp ' + lt;
      stateCell.innerHTML = emg ? '<span class="badge b-bad">EMERGENCY GREEN</span>' : held ? '<span class="badge b-ok">GREEN, HELD</span>' : `<span class="badge ${lt === 'green' ? 'b-ok' : lt === 'yellow' ? 'b-warn' : 'b-bad'}">${lampText[lt] || lt.toUpperCase()}</span>`;
      if (lt === 'green' || lt === 'yellow') { const left = sim.secondsLeft(k); timeCell.textContent = left === Infinity ? 'held' : Math.ceil(left) + ' s left'; }
      else { const w = sim.secondsUntilGreen(k); timeCell.textContent = w === null ? (sim.holdActive() ? 'manual hold' : 'after ambulance') : 'green in ' + Math.ceil(w) + ' s'; }
    });
    // green now
    const cur = sim.cur, curRoad = sim.arms[cur.arm] && sim.arms[cur.arm].road;
    const showing = curRoad && (cur.stage === 'green' || cur.stage === 'yellow');
    $('#sg-now').textContent = showing ? curRoad.name : 'All red';
    $('#sg-now-sub').textContent = showing ? `${JN.NAMES[cur.arm]} arm, ${cur.stage}${sim.isHeld(cur.arm) ? ', held' : ''}` : 'the crossing is being cleared';
    $('#sg-mode').textContent = modeText(); $('#sg-mode-sub').innerHTML = modeSub();
    const c = control();
    $('#sg-red').disabled = c.mode === 'Manual' && c.holdRoadId === 0;
    $('#sg-auto').disabled = c.mode !== 'Manual';
    $('#sg-next').disabled = $('#sg-switch').disabled = c.mode === 'Manual' || onJunction.length < 2;
    $('#sg-warn').innerHTML = (Runtime.offJunctionHold ? '<div class="err-box" style="margin-bottom:1rem"><b>Manual hold not active:</b> the road that is held green is not on the junction. Put it on an arm on the Live junction page, or return to automatic.</div>' : '')
      + (sim.preemptArm !== null ? '<div class="err-box" style="margin-bottom:1rem"><b>Emergency priority:</b> an ambulance holds the green. Manual control and switching are paused until it has passed.</div>' : '');
  };

  const offEvents = Runtime.subscribe((ev) => {                // the junction reports a lamp change: the server's counts moved
    if (ev.type !== 'signals' || !ev.signals) return;
    ev.signals.signals.forEach((x) => {
      const a = $(`[data-count="${x.roadId}"]`), b = $(`[data-count2="${x.roadId}"]`), l = $(`[data-last="${x.roadId}"]`);
      if (a) a.textContent = x.switchCount; if (b) b.textContent = x.switchCount; if (l) l.textContent = x.lastChange.slice(11);
    });
    const t = $('#sg-switches'); if (t) t.textContent = ev.signals.signals.reduce((n, x) => n + x.switchCount, 0);
  });
  tick();
  const timer = setInterval(tick, 250);
  LiveCtl = { stop() { clearInterval(timer); offEvents(); } };

  // ---------- actions ----------
  const reload = (r) => Pages.signals(root, r && r.message);
  const afterControl = async (r) => {
    if (r.control) { Runtime.applyControl(r.control); }
    if (r.command && !Runtime.command(r.command)) toast('The junction could not switch right now (an ambulance has priority, or fewer than two roads are on the junction).', 'err');
    await reload(r);
  };
  $$('[data-lamp-set]').forEach((b) => b.onclick = () => act(() => api(`/signals/${b.dataset.lampSet}/light`, { method: 'POST', body: { color: b.dataset.color } }), afterControl));
  $('#sg-next').onclick = () => act(() => api('/signals/switch', { method: 'POST', body: { action: 'next' } }), afterControl);
  $('#sg-switch').onclick = () => act(() => api('/signals/switch', { method: 'POST', body: { action: 'to', roadId: +$('#sg-to').value } }), afterControl);
  $('#sg-red').onclick = () => act(() => api('/signals/control', { method: 'POST', body: { action: 'all-red' } }), afterControl);
  $('#sg-auto').onclick = () => act(() => api('/signals/control', { method: 'POST', body: { action: 'auto' } }), afterControl);

  const afterTiming = async (r) => { Runtime.sync(await api('/state')); await reload(r); };
  $$('[data-save-timing]').forEach((b) => b.onclick = () => {
    const id = b.dataset.saveTiming;
    act(() => api(`/signals/${id}/timing`, { method: 'POST', body: { green: parseInt($('#tg-' + id).value, 10), yellow: parseInt($('#ty-' + id).value, 10) } }), afterTiming);
  });
  $('#ta-go').onclick = () => act(() => api('/signals/timing', { method: 'POST', body: { green: parseInt($('#ta-g').value, 10), yellow: parseInt($('#ta-y').value, 10) } }), afterTiming);

  const fill = (roadId) => {
    const x = sg.signals.find((s) => s.roadId === +roadId); if (!x) return;
    $('#si-road').value = String(x.roadId); $('#si-loc').value = x.location; $('#si-date').value = x.installed; $('#si-notes').value = x.notes;
  };
  $('#si-road').onchange = () => fill($('#si-road').value);
  $$('[data-edit]').forEach((b) => b.onclick = () => { fill(b.dataset.edit); $('#si-loc').focus(); });
  if (sg.signals.length) fill(sg.signals[0].roadId);
  $('#si-save').onclick = () => act(() => api(`/signals/${$('#si-road').value}/info`, { method: 'POST', body: { location: $('#si-loc').value, installed: $('#si-date').value, notes: $('#si-notes').value } }), reload);
};
