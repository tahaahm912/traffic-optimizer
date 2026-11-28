// Loads the real web page in jsdom and clicks through every page. Start the server on an EMPTY data folder first (see README.txt).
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
  ok($$('#nav a').length === 8, 'nav has 8 links, got ' + $$('#nav a').length);
  for (const id of ['live', 'signals', 'density', 'queues', 'search', 'generate', 'history']) {
    const o = await go(id);
    ok(o && !$('#main .err-box'), 'page renders: ' + id + ($('#main .err-box') ? ' ' + $('#main .err-box').textContent : ''));
  }

  // ---- live junction ----
  await go('live', '#lv-canvas');
  ok(w.__draws.frames > 0 && w.__draws.text.some((t) => /North: Main Boulevard/.test(t)), 'junction is drawn with the road names');
  ok($$('[data-arm]').length === 4 && $$('[data-amb]').length === 4, 'four arm selectors and four ambulance buttons');
  ok($$('#lv-mix .line').length === 5 && $$('.vlegend .vl').length === 5, 'vehicle type legend and counts');
  const simTypes = w.eval('Runtime').sim.arms.flatMap((a) => a.cars.map((c) => c.type));
  ok(simTypes.some((t) => t === 'Bike') && simTypes.some((t) => t !== 'Car'), 'bikes and other types are drawn on the junction: ' + [...new Set(simTypes)].join(','));
  ok($$('#lv-queues .qbox').length === 4, 'four queue panels');
  ok($('#lv-queues').textContent.includes('Main lane, front first') && $$('#lv-queues .vchip').length > 0, 'queue chips are listed');
  ok($('#lv-table').textContent.includes('Main Boulevard') && /52 \/ 60/.test($('#lv-table').textContent), 'signals table shows queue 52 / 60');
  ok(w.__draws.text.some((t) => /green in \d+s|\d+s left/.test(t)), 'signal countdown is drawn');

  // add a vehicle by hand from the junction page
  set('#lv-id', 'UI-CAR-1'); set('#lv-type', 'Truck'); set('#lv-road', '1'); set('#lv-wait', '7'); set('#lv-where', 'front');
  await click('#lv-go', 700);
  ok(/UI-CAR-1/.test(toastText()), 'manual add toast: ' + toastText());
  ok($('#lv-queues .qbox .vchip b').textContent === 'UI-CAR-1', 'new vehicle is first in the North queue');
  ok(/53 \/ 60/.test($('#lv-table').textContent), 'queue count went from 52 to 53');
  // lane rule
  set('#lv-id', 'UI-BAD'); set('#lv-type', 'Car'); set('#lv-em', false); set('#lv-lane', 'Emergency');
  await click('#lv-go', 500);
  ok(/Only emergency vehicles/.test(toastText()), 'car in the emergency lane is refused');
  set('#lv-lane', '');
  // generate one step
  await click('#lv-step', 800);
  ok(/Ran 1 step/.test(toastText()), 'one generation step ran');
  // release the front vehicle
  const beforeFront = $('#lv-queues .qbox .vchip b').textContent;
  await click('[data-rel]', 800);
  ok(/left the front of the queue/.test(toastText()), 'release toast');
  ok($('#lv-queues .qbox .vchip b').textContent !== beforeFront, 'front vehicle changed after release');
  // ambulance
  await click('[data-amb="2"]', 900);
  const st = await api('/state');
  ok(st.emergency && st.emergency.vehicleId.startsWith('AMB-'), 'server has an emergency after sending an ambulance');
  const sim = w.eval('LiveCtl').sim;
  ok(sim && sim.arms[2].amb.length === 1, 'ambulance is on screen on the south arm');
  ok($('#lv-queues').textContent.includes('AMB-'), 'ambulance shows in the emergency lane list');
  // let the sim run until the ambulance has passed and the page clears the emergency
  sim.timeScale = 8;
  ok(await waitFor(() => sim.arms[2].ambulancesPassed >= 1, 40000), 'ambulance reaches the far side');
  await sleep(1500);
  const st2 = await api('/state');
  ok(st2.emergency === null, 'emergency cleared on the server after the ambulance passed');
  ok((await api('/queues?limit=1')).queues.every((q) => q.emergencyCount === 0), 'emergency lane is empty again');

  // auto generation
  set('#lv-every', '3'); const stepBefore = (await api('/state')).step;
  const auto = $('#lv-auto'); auto.checked = true; auto.dispatchEvent(new w.Event('change'));
  ok(await waitFor(async () => true, 100), 'auto on');
  await sleep(3600);
  ok((await api('/state')).step > stepBefore, 'automatic generation advanced the simulation');
  auto.checked = false; auto.dispatchEvent(new w.Event('change'));

  // ---- vehicle queues page ----
  await go('queues', '#qv-go');
  ok($('#main').textContent.includes('Vehicles waiting') && $$('[data-rel]').length === 6, 'queues page lists six roads');
  set('#qv-id', 'UI-PAGE-1'); set('#qv-type', 'Bus'); set('#qv-road', '3'); set('#qv-lane', 'Main'); set('#qv-wait', '12'); set('#qv-where', 'back');
  await click('#qv-go', 700);
  ok(/UI-PAGE-1/.test(toastText()) && $('#main').textContent.includes('UI-PAGE-1'), 'vehicle added from the queues page');
  set('#fr', '3'); await click('#fg', 600);
  ok($$('#main tbody tr').length > 5 && $('#main').textContent.includes('Market Street') || $('#main').textContent.includes('R3'), 'filter by road');
  const del = $('[data-d="UI-PAGE-1"]');
  ok(!!del, 'delete button exists');
  if (del) { del.click(); await sleep(200); $('#myes').click(); await sleep(600); ok(!$('#main').textContent.includes('UI-PAGE-1'), 'vehicle removed'); }

  // ---- find a vehicle (hash table) and filters (linear search) ----
  await api('/vehicles', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ vehicleId: 'UI-FIND-1', type: 'Car', roadId: 2, where: 'back' }) });
  await api('/vehicles', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ vehicleId: 'UI-REL-1', type: 'Car', roadId: 2, where: 'front' }) });
  await api('/queues/2/release', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ lane: 'Main', count: 1 }) });
  await go('search', '#fs-go');
  ok(await waitFor(() => $$('#ht-out .bucket').length === 24), 'hash table buckets are drawn');
  set('#fs-id', 'ui-find-1'); await click('#fs-go', 700);
  ok(/UI-FIND-1/.test($('#fs-out').textContent) && /Waiting/.test($('#fs-out').textContent), 'found the new vehicle by ID, ignoring case');
  ok(/Number \d+ of \d+/.test($('#fs-out').textContent), 'shows its place in the queue');
  ok(/bucket/.test($('#fs-out .compare').textContent) && /Linear search/.test($('#fs-out .compare').textContent), 'hash vs linear comparison shown');
  ok($('#ht-out .bucket.hit .k.hit') && $('#ht-out .bucket.hit .k.hit').textContent === 'UI-FIND-1', 'its bucket is highlighted');
  await click('#fs-edit', 200); set('#ev-road', '4'); set('#ev-type', 'Truck'); $('#myes').click(); await sleep(800);
  ok(/UI-FIND-1 updated/.test(toastText()), 'vehicle updated: ' + toastText());
  const moved = await api('/vehicles/UI-FIND-1');
  ok(moved.vehicle.roadId === 4 && moved.vehicle.type === 'Truck' && moved.vehicle.track.length === 3, 'server has the new road, type and movement track');
  set('#fs-id', 'UI-REL-1'); await click('#fs-go', 700);
  ok(/Passed junction/.test($('#fs-out').textContent), 'a released vehicle is still found, with status Passed');
  set('#fs-id', 'NOT-THERE'); await click('#fs-go', 700);
  ok(/No vehicle with the ID/.test($('#fs-out').textContent), 'unknown ID is reported');
  set('#ff-type', 'Bus'); set('#ff-status', 'Waiting'); await click('#ff-go', 700);
  const typeCells = $$('#ff-out tbody tr td:nth-child(2)').map((td) => td.textContent);
  ok(typeCells.length > 0 && typeCells.every((t) => t.endsWith('Bus')), 'filter by type finds only buses');
  ok(/comparisons/.test($('#ff-out').textContent), 'filter reports its comparisons');
  ok($$('#dp-out tbody tr').length > 0, 'recently departed vehicles are listed');
  await go('queues', '#qv-go');
  ok($$('[data-e]').length > 0 && $('#main').textContent.includes('Vehicle types waiting'), 'queues page has edit buttons and type counts');

  // ---- generation page ----
  await go('generate', '#g-run');
  set('#g-steps', '2'); await click('#g-run', 700);
  ok(/Ran 2 step/.test($('#main').textContent), 'generator ran two steps and shows the result');
  set('#n-road', '6'); set('#n-count', '4'); await click('#n-go', 700);
  ok(/Generated 4 vehicle/.test($('#main').textContent), 'generate now');
  set('#l-a', '5'); set('#l-d', '4'); set('#l-s', '15'); set('#l-c', '120'); await click('#l-go', 700);
  const st3 = await api('/state');
  ok(st3.settings.maxArrivals === 5 && st3.settings.stepSeconds === 15 && st3.settings.queueCapacity === 120, 'settings saved');
  await go('generate', '#x-reset'); await click('#x-reset', 200); await sleep(100); $('#myes').click(); await sleep(700);
  ok((await api('/state')).totals.queued === 205 && (await api('/state')).step === 0, 'reset returns the sample queues');

  // ---- history ----
  await go('history');
  ok($('#main tbody') && $$('#main tbody tr').length > 0, 'history has events');
  ok(await api('/history?n=500').then((h) => h.events.some((e) => e.kind === 'Release' || e.kind === 'Vehicle' || e.kind === 'Simulation')), 'history has vehicle events');

  console.log(`UI checks passed: ${pass}  failed: ${fail}`);
  if (errors.length) { console.log('Page errors:'); errors.slice(0, 8).forEach((e) => console.log('  ' + e)); }
  process.exit(fail || errors.length ? 1 : 0);
})().catch((e) => { console.error(e); process.exit(2); });
