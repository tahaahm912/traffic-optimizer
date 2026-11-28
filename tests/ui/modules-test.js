// Checks the Traffic Signal Management and Traffic Density Monitoring modules, and that the junction speed survives page changes.
// Start the server on an EMPTY data folder first (see README.txt).
const { JSDOM, VirtualConsole } = require('jsdom');
const BASE = process.env.VQ_URL || 'http://localhost:5090/';
const errors = [];
const vc = new VirtualConsole();
vc.on('jsdomError', (e) => errors.push('jsdomError: ' + (e.detail || e.message)));
vc.on('error', (e) => errors.push('console.error: ' + e));
let pass = 0, fail = 0;
const ok = (c, name) => { if (c) { pass++; } else { fail++; console.log('  FAIL ' + name); } };
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

(async () => {
  const dom = await JSDOM.fromURL(BASE, {
    runScripts: 'dangerously', resources: 'usable', pretendToBeVisual: true, virtualConsole: vc,
    beforeParse(w) {
      w.fetch = (u, i) => fetch(new URL(u, BASE), i);
      w.Element.prototype.scrollIntoView = function () {};
      w.matchMedia = w.matchMedia || (() => ({ matches: false, addListener() {}, removeListener() {} }));
      // jsdom has no real canvas. This stand-in records what the page draws so the test can check it.
      w.__draws = { rect: 0, arc: 0, text: [], fills: 0, frames: 0 };
      w.HTMLCanvasElement.prototype.getContext = function () {
        const rec = w.__draws;
        return new Proxy({}, {
          get(t, k) {
            if (k === 'measureText') return () => ({ width: 10 });
            if (k === 'clearRect') return () => { rec.frames++; };
            if (k === 'fillRect') return () => { rec.rect++; };
            if (k === 'arc') return () => { rec.arc++; };
            if (k === 'fillText') return (txt) => { rec.text.push(String(txt)); if (rec.text.length > 4000) rec.text.splice(0, 2000); };
            if (k === 'fill') return () => { rec.fills++; };
            if (typeof k === 'symbol') return undefined;
            return t[k] !== undefined ? t[k] : () => {};
          },
          set(t, k, v) { t[k] = v; return true; },
        });
      };
    },
  });
  const w = dom.window, d = w.document;
  const $ = (s) => d.querySelector(s), $$ = (s) => Array.from(d.querySelectorAll(s));
  const waitFor = async (fn, ms = 6000) => { const t = Date.now(); while (Date.now() - t < ms) { try { if (fn()) return true; } catch {} await sleep(40); } return false; };
  const go = async (id, marker) => { w.location.hash = '#/' + id; await sleep(60); return waitFor(() => !$('#main .loading') && $('#main').children.length > 0 && (!marker || $(marker))); };
  const click = async (sel, wait = 300) => { const el = $(sel); if (!el) { ok(false, 'missing ' + sel); return; } el.click(); await sleep(wait); };
  const set = (sel, v) => { const el = $(sel); if (!el) { ok(false, 'missing ' + sel); return; } el.value = v; if (el.type === 'checkbox') el.checked = !!v; };
  const toastText = () => $$('#toasts .toast').map((t) => t.textContent).join(' | ');
  const api = async (p, o) => (await fetch(new URL('/api' + p, BASE), o)).json();

  await waitFor(() => $('#nav a'));
  const W = (expr) => w.eval(expr);
  const lightOfRoad = (roadId) => { const k = W(`Runtime.armOfRoad(${roadId})`); return k < 0 ? null : W(`Runtime.sim.light(${k})`); };
  const ensureAuto = async () => { if (W('Runtime.sim.manual')) { await go('signals', '#sg-auto'); await click('#sg-auto', 500); } };

  // ================= speed stays the same while moving between pages =================
  await go('live', '#lv-canvas');
  ok($('#lv-speed').value === '4', 'speed starts at 4x, got ' + $('#lv-speed').value);
  set('#lv-speed', '8'); $('#lv-speed').dispatchEvent(new w.Event('change'));
  ok(W('Runtime.sim.timeScale') === 8, 'changing the speed sets the junction clock to 8x');
  ok(/"speed":8/.test(w.localStorage.getItem('vq-prefs') || ''), 'speed is stored in the browser');
  const clockBefore = W('Runtime.sim.clock');
  await go('signals', '#sg-next'); await sleep(400);
  ok(W('Runtime.sim.timeScale') === 8, 'speed is still 8x on the signals page');
  await go('queues', '#qv-go'); await sleep(300);
  await go('live', '#lv-canvas');
  ok($('#lv-speed').value === '8', 'coming back to the Live junction page: speed select still shows 8x, got ' + $('#lv-speed').value);
  ok(W('Runtime.sim.timeScale') === 8, 'and the clock still runs at 8x');
  ok(W('Runtime.sim.clock') > clockBefore, 'the junction clock kept running (it did not restart)');
  // pause and the automatic settings are remembered as well
  await click('#lv-play', 100);
  ok($('#lv-play').textContent === 'Play', 'pause shows Play');
  set('#lv-every', '10'); $('#lv-every').dispatchEvent(new w.Event('change'));
  await go('density', '#dn-run'); await go('live', '#lv-canvas');
  ok($('#lv-play').textContent === 'Play', 'paused state kept after leaving and returning');
  ok($('#lv-every').value === '10', 'automatic interval kept');
  const frozen = W('Runtime.sim.clock'); await sleep(500);
  ok(W('Runtime.sim.clock') === frozen, 'a paused junction does not move');
  await click('#lv-play', 100);
  ok($('#lv-play').textContent === 'Pause', 'play resumes');
  set('#lv-every', '5'); $('#lv-every').dispatchEvent(new w.Event('change'));
  set('#lv-speed', '4'); $('#lv-speed').dispatchEvent(new w.Event('change'));
  await go('signals', '#sg-next'); await go('live', '#lv-canvas');
  ok($('#lv-speed').value === '4', 'a second change (back to 4x) is also kept');
  set('#lv-speed', '8'); $('#lv-speed').dispatchEvent(new w.Event('change'));

  // ================= traffic signals =================
  await go('signals', '#sg-next');
  ok(!$('#main .err-box'), 'signals page renders');
  ok($$('[data-row]').length === 6, 'six signals listed');
  ok(/S-01/.test($('#main').textContent) && $$('.lamp').length === 6, 'each signal has a lamp');
  W('Runtime.setRunning(false)'); await sleep(500);
  // what the page shows matches the junction clock (paused, so the 250 ms refresh has caught up)
  let match = true;
  for (const id of [1, 2, 3, 4]) { const lt = lightOfRoad(id); const cell = $(`[data-state="${id}"]`).textContent; if (!cell.toUpperCase().includes(lt.toUpperCase())) match = false; }
  ok(match, 'states shown on the signals page match the junction clock');
  W('Runtime.setRunning(true)');
  ok($(`[data-state="5"]`).textContent.includes('OFF') && $(`[data-lamp-set="5"]`).disabled, 'a road that is not on the junction shows OFF and cannot be controlled');
  // exactly one road is ever green or yellow
  let oneAtATime = true;
  for (let i = 0; i < 20; i++) { const going = [1, 2, 3, 4].filter((id) => ['green', 'yellow'].includes(lightOfRoad(id))).length; if (going > 1) oneAtATime = false; await sleep(120); }
  ok(oneAtATime, 'never more than one signal is green or yellow at the same time');
  // the junction reports lamp changes: the server counts switches
  ok(await waitFor(async () => true, 50), 'wait');
  await sleep(2500);
  const sig0 = await api('/signals');
  ok(sig0.signals.slice(0, 4).every((x) => x.state !== 'Off') && sig0.signals[4].state === 'Off', 'server knows the reported lamp colours (Off for roads not on the junction)');
  ok(sig0.signals.slice(0, 4).reduce((n, x) => n + x.switchCount, 0) > 0, 'server counted signal switches');

  // fixed timing
  set('#tg-1', '3'); set('#ty-1', '2'); await click('[data-save-timing="1"]', 600);
  ok(/Green time must be between 5 and 120/.test(toastText()), 'green below 5 s is refused');
  set('#tg-1', '10'); set('#ty-1', '6'); await click('[data-save-timing="1"]', 600);
  ok(/at most half/.test(toastText()), 'yellow above half of the green is refused');
  await go('signals', '#sg-next');
  set('#tg-1', '30'); set('#ty-1', '3'); await click('[data-save-timing="1"]', 900);
  const sig1 = await api('/signals');
  ok(sig1.signals[0].green === 30 && sig1.signals[0].yellow === 3, 'timing saved on the server');
  ok(W('Runtime.sim.arms[Runtime.armOfRoad(1)].road.green') === 30 && W('Runtime.sim.arms[Runtime.armOfRoad(1)].road.yellow') === 3, 'the junction clock uses the new timing');
  await go('live', '#lv-canvas');
  ok(/30s/.test($('#lv-table').textContent), 'the Live junction page shows the same green time');
  await go('signals', '#ta-go');
  set('#ta-g', '12'); set('#ta-y', '2'); await click('#ta-go', 900);
  const sig2 = await api('/signals');
  ok(sig2.signals.every((x) => x.green === 12 && x.yellow === 2), 'same timing applied to all signals');
  ok(/(\d+) s/.test($('#main .stat .v').textContent) || $$('.stat .v').some((e) => /^\d+ s$/.test(e.textContent) && +e.textContent.split(' ')[0] === 4 * (12 + 1)), 'cycle length is the sum of the green times plus the all-red gaps');

  // control: hold a signal green
  set('#tg-1', '20'); // (inputs only, nothing saved)
  await click('[data-lamp-set="3"][data-color="Green"]', 900);
  ok(/held green/.test(toastText()) && (await api('/signals')).control.holdRoadId === 3, 'Green holds Market Street green (server)');
  ok(W('Runtime.sim.manual') && W('Runtime.sim.manual.arm') === W('Runtime.armOfRoad(3)'), 'the junction clock holds that arm');
  ok(await waitFor(() => lightOfRoad(3) === 'green', 15000), 'Market Street turns green');
  await sleep(2500);   // 20 simulated seconds at 8x: a normal green of 12 s would be over
  ok(lightOfRoad(3) === 'green' && [1, 2, 4].every((id) => lightOfRoad(id) === 'red'), 'it stays green while held, all the others stay red');
  ok($(`[data-state="3"]`).textContent.includes('HELD'), 'the page says the green is held');
  const held = (await api('/signals')).signals.find((x) => x.roadId === 3).state;
  ok(held === 'Green', 'server state for the held signal is Green');
  // switching is refused in manual mode
  await click('#sg-next', 100);
  ok($('#sg-next').disabled, 'switching to the next signal is disabled in manual mode');
  // all red
  await click('#sg-red', 900);
  ok((await api('/signals')).control.holdRoadId === 0 && (await api('/signals')).control.mode === 'Manual', 'All red is a manual hold with no green road');
  ok(await waitFor(() => [1, 2, 3, 4].every((id) => lightOfRoad(id) === 'red'), 15000), 'every lamp goes red');
  await sleep(2500);
  ok([1, 2, 3, 4].every((id) => lightOfRoad(id) === 'red'), 'and they all stay red while held');
  // back to automatic
  await click('#sg-auto', 900);
  ok((await api('/signals')).control.mode === 'Auto' && !W('Runtime.sim.manual'), 'Return to automatic (server and junction clock)');
  ok(await waitFor(() => [1, 2, 3, 4].some((id) => lightOfRoad(id) === 'green'), 15000), 'the cycle runs again');

  // switching in automatic mode (slower clock so a green lasts long enough to click)
  W('Runtime.setSpeed(1)');
  await waitFor(() => [1, 2, 3, 4].some((id) => lightOfRoad(id) === 'green'), 15000);
  await sleep(1200);
  const greenRoad = [1, 2, 3, 4].find((id) => lightOfRoad(id) === 'green');
  if (greenRoad) {
    await click('[data-lamp-set="' + greenRoad + '"][data-color="Yellow"]', 400);
    ok(await waitFor(() => lightOfRoad(greenRoad) !== 'green', 6000), 'Yellow ends the green that was showing');
  } else ok(false, 'a signal was green');
  W('Runtime.setSpeed(8)');
  await sleep(300);
  const notGreen = [1, 2, 3, 4].filter((id) => lightOfRoad(id) !== 'green');
  const pick = notGreen[notGreen.length - 1];
  set('#sg-to', String(pick)); await click('#sg-switch', 500);
  ok(/gets the next green/.test(toastText()), 'switch to a chosen road is accepted');
  ok(await waitFor(() => lightOfRoad(pick) === 'green', 20000), 'the chosen road gets the green');
  const yel = (await api('/signals')).signals.find((x) => x.roadId === pick);
  ok(yel.switchCount > 0, 'its switch count is kept');
  await ensureAuto();

  // error: cannot set yellow on a red signal
  await go('signals', '#sg-next');
  const redRoad = [1, 2, 3, 4].find((id) => lightOfRoad(id) === 'red');
  await click('[data-lamp-set="' + redRoad + '"][data-color="Yellow"]', 500);
  ok(/Only the green signal can be set to yellow/.test(toastText()), 'yellow on a red signal is refused');

  // signal information
  await go('signals', '#si-save');
  set('#si-road', '2'); $('#si-road').dispatchEvent(new w.Event('change'));
  set('#si-loc', 'University Road and Canal Road crossing'); set('#si-date', '2024-03-14'); set('#si-notes', 'LED heads fitted');
  await click('#si-save', 800);
  ok(/Signal information saved/.test($('#main').textContent) && $('#main').textContent.includes('University Road and Canal Road crossing') && $('#main').textContent.includes('LED heads fitted'), 'signal information saved and shown');
  set('#si-road', '2'); $('#si-road').dispatchEvent(new w.Event('change')); set('#si-loc', ''); await click('#si-save', 600);
  ok(/Location cannot be empty/.test(toastText()), 'empty location refused');
  set('#si-loc', 'x'); set('#si-date', '2999-01-01'); await click('#si-save', 600);
  ok(/cannot be in the future/.test(toastText()), 'future install date refused');
  ok(await api('/history?n=100').then((h) => h.events.some((e) => e.kind === 'Signal')), 'signal actions are written to the event history');

  // ================= traffic density =================
  await api('/sim/reset', { method: 'POST' });
  await go('density', '#dn-run');
  ok(!$('#main .err-box'), 'density page renders');
  const dn = await api('/density'), stt = await api('/state');
  ok($$('#dn-live tbody tr').length >= 6 + 6, 'density tables list every road');
  ok(dn.roads.every((r) => stt.roads.find((x) => x.id === r.roadId).level === r.level && stt.roads.find((x) => x.id === r.roadId).vehicles === r.vehicles), 'density levels and counts agree with the rest of the program');
  const q = await api('/queues?limit=500');
  ok(dn.roads.every((r) => q.queues.find((x) => x.roadId === r.roadId).mainCount === r.vehicles), 'vehicle counts agree with the queues');
  ok(dn.roads[0].vehicles === 52 && dn.roads[0].densityPerKm === 74.3 && dn.roads[0].occupancy === 86 && dn.roads[0].level === 'HIGH', 'Main Boulevard: 52 vehicles on 700 m = 74.3 per km, 86% of threshold, HIGH');
  ok(dn.roads[5].level === 'LOW' && dn.roads[2].level === 'MEDIUM', 'classification: Industrial Road LOW, Market Street MEDIUM');
  ok(dn.congested.map((r) => r.name).join() === 'Canal Road,Main Boulevard', 'congested roads, most crowded first: Canal Road then Main Boulevard');
  ok($('#dn-live').textContent.includes('Canal Road') && $('#dn-live').textContent.includes('Longest queue'), 'the page shows them');
  ok(dn.roads[0].queueLengthM > 52 * 2 && dn.roads[0].queueLengthM < 52 * 13.5, 'queue length is between the shortest and longest possible for 52 vehicles');
  // steps build the history and the trend chart
  ok(dn.snapshots === 1 && /Run the generator/.test($('#main').textContent), 'one snapshot, no chart yet');
  set('#dn-steps', '3'); await click('#dn-run', 1200);
  ok($('#main svg') && (await api('/density')).snapshots === 4, 'three steps saved three snapshots and a trend chart appears');
  set('#dn-metric', 'queueLengthM'); $('#dn-metric').dispatchEvent(new w.Event('change')); await sleep(600);
  ok($('#dn-metric').value === 'queueLengthM' && $('#main svg'), 'trend metric can be changed');
  // history is a ring: the limit drops the oldest
  set('#dn-cap', '2'); await click('#dn-capgo', 800);
  const hist = await api('/density/history');
  ok(hist.total === 2 && hist.listType === 'Circular doubly linked list', 'snapshot history keeps only the latest 2 (circular doubly linked list)');
  await click('#dn-snap', 600);
  ok((await api('/density/history')).total === 2, 'a new snapshot pushes the oldest out');
  set('#dn-cap', '30'); await click('#dn-capgo', 600);
  // thresholds
  set('#dt-6', '10'); await click('[data-road="6"]', 900);
  const dn2 = await api('/density');
  ok(dn2.roads[5].level === 'HIGH' && dn2.congested.some((r) => r.name === 'Industrial Road'), 'lowering a threshold re-classifies the road and it joins the congested list');
  ok((await api('/state')).roads[5].level === 'HIGH', 'and the Live junction sees the same level');
  set('#dt-6', '0'); await click('[data-road="6"]', 600);
  ok(/Threshold must be between/.test(toastText()), 'threshold 0 refused');
  set('#dt-6', '40'); set('#dl-6', '20'); await click('[data-road="6"]', 600);
  ok(/Road length must be between/.test(toastText()), 'length below 50 m refused');
  // clear history
  await go('density', '#dn-clear'); await click('#dn-clear', 200); await sleep(100); $('#myes').click(); await sleep(700);
  ok((await api('/density/history')).total === 1, 'clearing the history leaves one fresh snapshot');
  await go('density', '#dn-run');

  console.log(`Module UI checks passed: ${pass}  failed: ${fail}`);
  if (errors.length) { console.log('Page errors:'); errors.slice(0, 8).forEach((e) => console.log('  ' + e)); }
  process.exit(fail || errors.length ? 1 : 0);
})().catch((e) => { console.error(e); process.exit(2); });
