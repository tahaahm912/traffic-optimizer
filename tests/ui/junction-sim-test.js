// Headless test of the four-way junction: signals, car movement and ambulance priority. No browser, server or packages needed.
// Run:  node junction-sim-test.js
const J = require('../../src/VehicleQueue.Web/wwwroot/js/vq-junction-sim.js');
let pass = 0, fail = 0;
const ok = (c, name) => { if (c) pass++; else { fail++; console.log('  FAIL ' + name); } };
const road = (id, vehicles, threshold, green) => ({
  id, name: 'R' + id, vehicles, threshold, loadPercent: Math.floor((vehicles * 100) / threshold),
  level: vehicles * 100 < 40 * threshold ? 'LOW' : vehicles * 100 < 80 * threshold ? 'MEDIUM' : 'HIGH', currentGreen: green,
});
const four = (g = 20) => [road(1, 52, 60, g), road(2, 38, 60, g), road(3, 27, 50, g), road(4, 61, 70, g)];
const H = 1 / 30;

/** Run the sim for 'seconds' of SIMULATED time in small steps, calling hook after each step. */
function run(sim, seconds, hook) {
  const steps = Math.round(seconds / H);
  const saved = sim.timeScale; sim.timeScale = 1;
  for (let i = 0; i < steps; i++) { sim.update(H); if (hook) hook(i); }
  sim.timeScale = saved;
}

/** Checks done on every tiny step: no car overlaps, one direction at a time in the crossing, nobody crosses a stop line unless green. */
function guard(sim) {
  const stats = { overlaps: 0, shared: 0, redCross: 0, greenCross: 0 };
  const realStepArm = sim.stepArm.bind(sim);
  sim.stepArm = (arm, h) => {
    const light = sim.light(arm.index);
    const before = arm.cars.map((c) => c.x), beforeAmb = arm.amb.map((c) => c.x);
    realStepArm(arm, h);
    const check = (list, was) => {
      const off = was.length - list.length;     // some left at the front
      list.forEach((c, k) => { const w = was[k + off]; if (w !== undefined && w <= J.STOP && c.x > J.STOP + 1e-9) { if (light === 'green') stats.greenCross++; else stats.redCross++; } });
    };
    check(arm.cars, before); check(arm.amb, beforeAmb);
  };
  return { stats, after() {
    for (const arm of sim.arms) for (const list of [arm.cars, arm.amb]) for (let k = 1; k < list.length; k++) {
      if (list[k - 1].x - list[k - 1].len - list[k].x < J.MIN_GAP - 0.001) stats.overlaps++;
    }
    const inBox = sim.arms.filter((a) => a.cars.some((c) => sim.inBox(c)) || a.amb.some((c) => sim.inBox(c))).length;
    if (inBox > 1) stats.shared++;
  } };
}

// 1. setup and car counts
{
  const sim = new J({ seed: 1 });
  sim.setArms(four());
  ok(sim.arms.every((a) => a.road), 'four arms active');
  ok(sim.arms[3].target > sim.arms[2].target || sim.arms[3].target === sim.maxCars(), 'busier road shows more cars: ' + sim.arms.map((a) => a.target).join(','));
  ok(sim.arms.every((a) => a.target <= sim.maxCars()), 'car count never exceeds what fits (max ' + sim.maxCars() + ')');
  ok(sim.arms[0].cars.length === sim.arms[0].target, 'arm starts with its target number of cars');
  sim.setArms([road(1, 0, 60, 20), null, road(3, 600, 50, 20), null]);
  ok(sim.arms[0].target === 0 && sim.arms[2].target === sim.maxCars() && sim.arms[1].road === null, 'zero vehicles gives no cars, huge count is capped, null arm is closed');
  ok(sim.light(1) === 'off', 'closed arm has no signal');
}

// 2. normal cycle, long run
{
  const sim = new J({ seed: 3 });
  sim.setArms(four(20));
  const g = guard(sim);
  const stages = [];
  let last = { ...sim.cur }, stageStart = sim.clock;
  run(sim, 1500, () => {
    g.after();
    if (sim.cur.arm !== last.arm || sim.cur.stage !== last.stage) { stages.push({ arm: last.arm, stage: last.stage, dur: sim.clock - stageStart }); stageStart = sim.clock; last = { arm: sim.cur.arm, stage: sim.cur.stage }; }
  });
  ok(g.stats.overlaps === 0, 'no overlapping cars: ' + g.stats.overlaps);
  ok(g.stats.shared === 0, 'never two directions in the crossing together: ' + g.stats.shared);
  ok(g.stats.redCross === 0, 'nobody crossed a stop line on red/yellow: ' + g.stats.redCross);
  ok(g.stats.greenCross > 300, 'cars did cross on green: ' + g.stats.greenCross);
  const greens = stages.filter((s) => s.stage === 'green' || s.stage === 'yellow');
  const order = stages.filter((s) => s.stage === 'green').map((s) => s.arm).join('');
  ok(/^(0123)+0?1?2?3?$/.test(order) || order.split('').every((a, i, arr) => i === 0 || +a === (+arr[i - 1] + 1) % 4), 'lights take turns clockwise N,E,S,W: ' + order.slice(0, 16));
  const perArm = [0, 1, 2, 3].map((a) => { const gs = stages.filter((s) => s.arm === a && s.stage === 'green').map((s) => s.dur), ys = stages.filter((s) => s.arm === a && s.stage === 'yellow').map((s) => s.dur); return gs.slice(1, -1).map((d, i) => d + ys[i + 1]); });
  ok(perArm.every((arr) => arr.length > 5 && arr.every((d) => Math.abs(d - 20) < 0.15)), 'every approach gets its 20 s (green plus yellow): ' + perArm.map((a) => a[0] && a[0].toFixed(2)).join(','));
  const reds = stages.filter((s) => s.stage === 'allred').map((s) => s.dur);
  ok(reds.length > 20 && reds.every((d) => d >= 1 - 0.05 && d <= 4), `all-red clearance between phases is 1 to 4 s (min ${Math.min(...reds).toFixed(2)}, max ${Math.max(...reds).toFixed(2)})`);
  ok(sim.arms.every((a) => a.exited > 15), 'every approach passed cars: ' + sim.arms.map((a) => a.exited).join(','));
  const counts = sim.arms.map((a) => a.cars.length);
  ok(counts.every((n, i) => n >= sim.arms[i].target - 1 && n <= sim.arms[i].target), `cars on each approach stay at their target ${counts.join(',')} vs ${sim.arms.map((a) => a.target).join(',')}`);
}

// 3. ambulance on a RED approach while another approach is green: immediate yellow, then green for the ambulance
function ambulanceScenario(armWithAmb, warmup) {
  const sim = new J({ seed: 7 });
  sim.setArms(four(20));
  const g = guard(sim);
  run(sim, warmup, () => g.after());
  const greenBefore = sim.cur.arm, stageBefore = sim.cur.stage;
  const t0 = sim.clock;
  const amb = sim.dispatchAmbulance(armWithAmb);
  const info = { sim, g, amb, t0, greenBefore, stageBefore, yellowAfter: null, greenAt: null, crossedAt: null, clearedAt: null, waited: 0, boxConflict: 0, seenStages: [] };
  sim.onEvent = (e) => { if (e.type === 'cleared') info.clearedAt = e.clock - t0; };
  let prevX = amb ? amb.x : 0;
  run(sim, 30, () => {
    g.after();
    const dt = sim.clock - t0;
    if (info.yellowAfter === null && stageBefore === 'green' && greenBefore !== armWithAmb && sim.light(greenBefore) === 'yellow') info.yellowAfter = dt;
    if (info.greenAt === null && sim.light(armWithAmb) === 'green') info.greenAt = dt;
    if (amb) {
      if (info.crossedAt === null && amb.x > J.STOP) { info.crossedAt = dt; info.crossedLight = sim.light(armWithAmb); }
      if (amb.x > J.STOP - 70 && amb.x <= J.STOP + 1 && amb.v < 3) info.waited += H;
    }
    prevX = amb ? amb.x : prevX;
  });
  info.stats = g.stats;
  return info;
}
{
  const r = ambulanceScenario(2, 6.0);       // arm 0 (N) is green about 6 s in, ambulance comes from S
  ok(r.greenBefore === 0 && r.stageBefore === 'green', 'setup: north is green when the ambulance arrives');
  ok(r.yellowAfter !== null && r.yellowAfter <= 0.1, `the green road goes yellow immediately (after ${r.yellowAfter && r.yellowAfter.toFixed(2)} s)`);
  ok(r.greenAt !== null && r.greenAt <= 4.0, `the ambulance's road is green within 4 s of detection (${r.greenAt && r.greenAt.toFixed(2)} s)`);
  ok(r.greenAt !== null && r.greenAt < 18, 'without priority the south light would have waited ' + 'about 54 s; it was ' + (r.greenAt && r.greenAt.toFixed(1)) + ' s');
  ok(r.crossedAt !== null && r.crossedLight === 'green', 'the ambulance crossed the stop line on green (' + r.crossedLight + ')');
  ok(r.waited <= 2.5, `the ambulance hardly had to wait at the line (${r.waited.toFixed(2)} s)`);
  ok(r.clearedAt !== null && r.clearedAt < 12, `priority ended after it passed (${r.clearedAt && r.clearedAt.toFixed(1)} s after detection)`);
  ok(r.stats.shared === 0 && r.stats.redCross === 0 && r.stats.overlaps === 0, 'no conflicts in the crossing during priority: ' + JSON.stringify(r.stats));
}
// every combination of green arm and ambulance arm, at several moments in the cycle
{
  let worstGreen = 0, worstYellow = 0, bad = 0, runs = 0, worstWait = 0;
  for (const warm of [1, 5, 10, 17.5, 18.5, 19.5, 20.5, 22, 30]) for (let a = 0; a < 4; a++) {
    const r = ambulanceScenario(a, warm); runs++;
    if (r.greenAt === null || r.crossedAt === null || r.clearedAt === null || r.crossedLight !== 'green') bad++;
    if (r.greenAt > worstGreen) worstGreen = r.greenAt;
    if (r.yellowAfter !== null && r.yellowAfter > worstYellow) worstYellow = r.yellowAfter;
    worstWait = Math.max(worstWait, r.waited);
    if (r.stats.shared || r.stats.redCross || r.stats.overlaps) bad++;
  }
  ok(bad === 0, `${runs} ambulance cases (every arm, nine moments in the cycle): all passed on green with no conflicts (${bad} bad)`);
  ok(worstGreen <= 4.0, `worst time from detection to green for the ambulance's road: ${worstGreen.toFixed(2)} s`);
  ok(worstYellow <= 0.1, `worst time for the green road to start yellow: ${worstYellow.toFixed(2)} s`);
  ok(worstWait <= 2.5, `worst wait of an ambulance at the line: ${worstWait.toFixed(2)} s`);
}

// 4. after the ambulance has gone the normal cycle carries on
{
  const sim = new J({ seed: 9 });
  sim.setArms(four(20));
  run(sim, 6);
  sim.dispatchAmbulance(2);
  let clearedAt = null; sim.onEvent = (e) => { if (e.type === 'cleared') clearedAt = sim.clock; };
  run(sim, 15);
  ok(clearedAt !== null && sim.preemptArm === null, 'priority released');
  const greensSeen = new Set(); let stuck = 0;
  run(sim, 120, () => { if (sim.cur.stage === 'green') greensSeen.add(sim.cur.arm); });
  ok(greensSeen.size === 4, 'all four approaches get green again after the ambulance: ' + [...greensSeen].join(','));
  ok(sim.arms[2].ambulancesPassed === 1 && sim.arms.every((a) => a.amb.length === 0), 'the ambulance went through and left the screen');
}

// 5. ambulance on the approach that is already green: nothing changes, it just drives through
{
  const sim = new J({ seed: 11 });
  sim.setArms(four(20));
  run(sim, 4);
  ok(sim.cur.arm === 0 && sim.cur.stage === 'green', 'setup: north green');
  const amb = sim.dispatchAmbulance(0);
  let leftGreenEarly = false, crossed = null; const t0 = sim.clock;
  run(sim, 8, () => { if (!amb.passed && sim.light(0) !== 'green') leftGreenEarly = true; if (crossed === null && amb.x > J.STOP) crossed = sim.clock - t0; });
  ok(!leftGreenEarly, 'the light stays green until the ambulance has gone through the crossing');
  run(sim, 6); ok(sim.cur.arm !== 0 || sim.cur.stage !== 'green', 'and then the normal cycle moves on within a few seconds');
  ok(crossed !== null && crossed < 4.5, 'it crosses without stopping (' + (crossed && crossed.toFixed(2)) + ' s)');
}

// 5b. regression: after an ambulance on the green road, the next road in turn gets green, not the same road again
{
  const sim = new J({ seed: 11 });
  sim.setArms(four(20)); run(sim, 4); sim.dispatchAmbulance(0);
  const seq = []; let lastKey = '';
  run(sim, 70, () => { const k = sim.cur.arm + sim.cur.stage; if (k !== lastKey) { lastKey = k; if (sim.cur.stage === 'green') seq.push(sim.cur.arm); } });
  ok(seq.join('') === '0123', 'green sequence after an ambulance on the green road is N, E, S, W (got ' + seq.join('') + ')');
}

// 6. ambulance while the approach is in its own yellow, and while the controller is in all-red heading to a different road
{
  const sim = new J({ seed: 12 });
  sim.setArms(four(20));
  run(sim, 18.5);
  ok(sim.cur.arm === 0 && sim.cur.stage === 'yellow', 'setup: north is yellow (' + sim.cur.stage + ')');
  sim.dispatchAmbulance(0);
  run(sim, 0.2);
  ok(sim.light(0) === 'green', 'yellow of the ambulance road turns back to green');
  const sim2 = new J({ seed: 13 });
  sim2.setArms(four(20));
  run(sim2, 20.3);
  ok(sim2.cur.stage === 'allred' && sim2.cur.arm === 0, 'setup: all-red after north (' + sim2.cur.stage + ')');
  sim2.dispatchAmbulance(3);
  const t0 = sim2.clock; let greenAt = null;
  run(sim2, 6, () => { if (greenAt === null && sim2.light(3) === 'green') greenAt = sim2.clock - t0; });
  ok(greenAt !== null && greenAt < 2, 'during all-red the ambulance road (W) jumps the queue, green after ' + (greenAt && greenAt.toFixed(2)) + ' s');
  ok(sim2.arms.every((a, i) => i === 3 || sim2.light(i) !== 'green' || sim2.cur.arm === i), 'only one road green');
}

// 7. two ambulances on different roads: served one after the other, in the order they were detected
{
  const sim = new J({ seed: 15 });
  sim.setArms(four(20));
  const g = guard(sim);
  run(sim, 3);
  const a1 = sim.dispatchAmbulance(1); run(sim, 0.5, () => g.after()); const a2 = sim.dispatchAmbulance(3);
  const order = []; sim.onEvent = (e) => { if (e.type === 'preempt' || e.type === 'cleared') order.push(e.type[0] + e.arm); };
  let c1 = null, c2 = null; const t0 = sim.clock;
  run(sim, 40, () => { g.after(); if (c1 === null && a1.x > J.STOP) c1 = sim.clock - t0; if (c2 === null && a2.x > J.STOP) c2 = sim.clock - t0; });
  ok(c1 !== null && c2 !== null && c1 < c2, `both ambulances got through, east first (${c1 && c1.toFixed(1)} s then ${c2 && c2.toFixed(1)} s)`);
  ok(g.stats.shared === 0 && g.stats.redCross === 0, 'no conflicts with two ambulances: ' + JSON.stringify(g.stats));
  ok(sim.preemptArm === null && sim.arms[1].ambulancesPassed === 1 && sim.arms[3].ambulancesPassed === 1, 'priority fully released afterwards');
}

// 8. two ambulances on the same road: green is held until both have passed
{
  const sim = new J({ seed: 16 });
  sim.setArms(four(20));
  run(sim, 2);
  const a1 = sim.dispatchAmbulance(2); run(sim, 1.5); const a2 = sim.dispatchAmbulance(2);
  ok(a1 && a2, 'both dispatched');
  let lostGreen = 0;
  run(sim, 15, () => { if (sim.preemptArm === 2 && a2.x <= J.BOX + 3 && sim.light(2) !== 'green' && sim.clock > 5) lostGreen++; });
  ok(lostGreen === 0, 'green is held until the second ambulance has passed');
  ok(sim.arms[2].ambulancesPassed === 2, 'both passed');
}

// 9. a road with no signal arm, or a single open arm
{
  const sim = new J({ seed: 17 });
  sim.setArms([null, road(2, 20, 60, 20), null, null]);
  ok(sim.dispatchAmbulance(0) === null, 'no ambulance can be sent onto a closed arm');
  run(sim, 100);
  ok(sim.light(1) === 'green', 'a single open road simply stays green');
  const a = sim.dispatchAmbulance(1); run(sim, 8);
  ok(a.x > J.BOX, 'and an ambulance goes straight through it');
  sim.setArms([null, null, null, null]); run(sim, 2); ok(true, 'no roads at all does not crash');
}

// 10. a longer green lets more cars through
{
  const run2 = (gN, gE) => { const sim = new J({ seed: 21 }); sim.setArms([road(1, 90, 60, gN), road(2, 90, 60, gE), null, null]); run(sim, 900); return [sim.arms[0].exited, sim.arms[1].exited]; };
  const [a, b] = run2(40, 10); ok(a > b * 1.5, `longer green passes more cars: ${a} vs ${b}`);
  const [c, d] = run2(10, 40); ok(d > c * 1.5, `and it follows the green, not the arm: ${c} vs ${d}`);
}

// 11. changing data keeps the phase and the cars; remapping a road resets that arm
{
  const sim = new J({ seed: 22 });
  sim.setArms(four(20)); run(sim, 30);
  const armBefore = sim.cur.arm, cars0 = sim.arms[0].cars.length;
  const changed = four(20); changed[0].vehicles = 30; changed[0].loadPercent = 50; changed[1].currentGreen = 35;
  sim.setArms(changed);
  ok(sim.cur.arm === armBefore, 'phase kept after a data refresh');
  ok(sim.arms[0].cars.length >= Math.min(cars0, sim.arms[0].target) && sim.arms[1].road.green === 35, 'cars kept and the new green time used');
  sim.setArms([road(9, 40, 60, 20), changed[1], changed[2], changed[3]]);
  ok(sim.arms[0].road.id === 9 && sim.arms[0].cars.length === sim.arms[0].target, 'a different road on an arm gets a fresh set of cars');
}

// 12. a very long frame (tab was hidden) does not break anything
{
  const sim = new J({ seed: 23 }); sim.setArms(four(20)); sim.update(30);
  ok(sim.arms.every((a) => a.cars.every((c) => Number.isFinite(c.x))), 'long frame is handled');
}

// 13. the crossing rule on its own: a car from another direction is still in the crossing
{
  const sim = new J({ seed: 31 });
  sim.setArms(four(20)); run(sim, 3);                       // north is green and has a queue
  const stuck = { x: 20, len: 30, v: 0, pace: 1, color: '#fff' };
  sim.arms[1].cars = [stuck];                               // an east car sits in the middle of the crossing
  ok(sim.foreignInBox(0) && sim.boxBusy(), 'setup: a car from the east is in the crossing');
  ok(sim.gateOpen(0) === false, 'north is green but its gate stays closed while the crossing is occupied');
  const northBefore = sim.arms[0].cars.map((c) => c.x);
  const front = sim.arms[0].cars[0]; front.x = J.STOP - 2; front.v = 0;
  for (let i = 0; i < 60; i++) { sim.stepArm = sim.stepArm; sim.update(H); sim.arms[1].cars = [stuck]; stuck.x = 20; }
  ok(front.x <= J.STOP + 0.01, 'a north car waiting at the line did not enter the occupied crossing (x ' + front.x.toFixed(1) + ')');
  // all-red must also wait for the crossing to be empty
  const sim2 = new J({ seed: 32 });
  sim2.setArms(four(20)); run(sim2, 19.5);
  const blocker = { x: 20, len: 30, v: 0, pace: 1, color: '#fff' };
  let waitedInAllRed = null, prevStage = sim2.cur.stage, prevT = sim2.cur.t;
  for (let i = 0; i < 400 && waitedInAllRed === null; i++) {
    sim2.arms[2].cars = [blocker]; blocker.x = 20;
    sim2.update(H);
    if (prevStage === 'allred' && sim2.cur.stage === 'green') waitedInAllRed = prevT;
    prevStage = sim2.cur.stage; prevT = sim2.cur.t;
  }
  ok(waitedInAllRed !== null && waitedInAllRed >= 5.8, 'the next light waits while a car is still in the crossing (all-red lasted ' + (waitedInAllRed && waitedInAllRed.toFixed(2)) + ' s)');
  ok(waitedInAllRed !== null && waitedInAllRed <= 6.1, 'but the wait is capped at 6 s, so a stuck car cannot freeze the junction');
}

// ---------- signal management hooks: manual hold, all red, switching, own yellow time ----------
{
  const sim = new JunctionSim({ timeScale: 1, seed: 7 });
  sim.setArms(four(20));
  const g = guard(sim);
  const going = () => [0, 1, 2, 3].filter((i) => ['green', 'yellow'].includes(sim.light(i)));
  // hold arm 2 green
  sim.setManual({ arm: 2 });
  run(sim, 15);
  ok(sim.light(2) === 'green' && sim.isHeld(2), 'a held arm becomes green');
  run(sim, 120);
  ok(sim.light(2) === 'green' && [0, 1, 3].every((i) => sim.light(i) === 'red'), 'and stays green far longer than its 20 s, all others red');
  ok(sim.secondsLeft(2) === Infinity && sim.secondsUntilGreen(0) === null, 'no countdown while held');
  // all red
  sim.setManual({ arm: null });
  run(sim, 10);
  ok([0, 1, 2, 3].every((i) => sim.light(i) === 'red'), 'all-red hold turns every lamp red');
  run(sim, 60);
  ok([0, 1, 2, 3].every((i) => sim.light(i) === 'red'), 'and keeps them red');
  // hold a different arm from all red
  sim.setManual({ arm: 1 });
  run(sim, 15);
  ok(sim.light(1) === 'green' && going().length === 1, 'holding another arm from all red gives it the green');
  // switching from held green goes through yellow, never two at once
  let twoAtOnce = false, sawYellow = false;
  sim.setManual({ arm: 3 });
  run(sim, 15, () => { if (going().length > 1) twoAtOnce = true; if (sim.light(1) === 'yellow') sawYellow = true; });
  ok(sim.light(3) === 'green' && !twoAtOnce && sawYellow, 'changing the held arm goes through yellow and all-red, never two lamps at once');
  // release: automatic cycle resumes
  sim.setManual(null);
  let seen = new Set();
  run(sim, 120, () => { for (const i of going()) seen.add(i); });
  ok(seen.size === 4, 'after release every arm gets a green again');
  // next / switch
  sim.setManual(null);
  run(sim, 3);
  const cur = sim.cur.arm;
  ok(sim.requestNext() === true, 'requestNext accepted in automatic mode');
  run(sim, 6);
  ok(sim.cur.arm !== cur || sim.cur.stage !== 'green', 'the green moved on early');
  const want = [0, 1, 2, 3].find((i) => i !== sim.cur.arm && sim.light(i) === 'red');
  ok(sim.requestSwitch(want) === true, 'requestSwitch accepted');
  run(sim, 15);
  ok(sim.light(want) === 'green', 'the chosen arm gets the next green');
  sim.setManual({ arm: 0 });
  ok(sim.requestNext() === false && sim.requestSwitch(1) === false, 'switch commands are refused during a manual hold');
  // ambulance wins over a manual hold, then the hold carries on
  sim.setManual({ arm: 0 }); run(sim, 15);
  let cleared = false, ambGreen = false, heldGreenDuring = false;
  sim.onEvent = (e) => { if (e.type === 'cleared') cleared = true; };
  sim.dispatchAmbulance(2);
  run(sim, 30, () => { if (sim.preemptArm === 2 && sim.light(2) === 'green') ambGreen = true; if (sim.preemptArm === 2 && sim.light(0) === 'green') heldGreenDuring = true; });
  ok(ambGreen && !heldGreenDuring, 'an ambulance overrides the manual hold');
  ok(cleared && sim.light(0) === 'green' && sim.isHeld(0), 'after the ambulance the manual hold carries on');
  ok(g.stats.overlaps === 0 && g.stats.shared === 0 && g.stats.redCross === 0, 'no overlaps, no shared crossing, nobody crossed on red (' + JSON.stringify(g.stats) + ')');

  // the signal's own yellow time
  const s2 = new JunctionSim({ timeScale: 1, seed: 3 });
  const r4 = four(30); r4[0].yellow = 5;
  s2.setArms(r4);
  ok(s2.yellowLength(s2.arms[0]) === 5 && s2.yellowLength(s2.arms[1]) === 2, 'yellow time follows the signal setting, 2 s when none is given');
  const r5 = four(10); r5[0].yellow = 5; s2.setArms(r5);
  ok(s2.yellowLength(s2.arms[0]) === 5, 'yellow up to half the green is allowed');
}

// ---------- vehicle types: the vehicles drawn follow the real queue's types, front first, with their own sizes
{
  const sim = new J({ seed: 41 });
  const r = road(1, 40, 60, 20); r.types = ['Bike', 'Bus', 'Truck', 'Car'];
  sim.setArms([r, null, null, null]);
  const shown = sim.arms[0].cars.map((c) => c.type);
  ok(shown.length >= 3 && shown[0] === 'Bike' && shown[1] === 'Bus' && shown[2] === 'Truck', 'drawn vehicles follow the queue types in order: ' + shown.join(','));
  const len = (t) => sim.arms[0].cars.find((c) => c.type === t).len;
  ok(len('Bike') < 20 && len('Bus') > 50 && len('Truck') >= 46, 'bikes are short, buses and trucks are long');
  run(sim, 120);
  const cars = sim.arms[0].cars;
  let overlaps = 0; for (let k = 1; k < cars.length; k++) if (cars[k - 1].x - cars[k - 1].len - cars[k].x < J.MIN_GAP - 0.001) overlaps++;
  ok(sim.arms[0].exited > 10 && overlaps === 0, `mixed traffic flows with no overlaps (${sim.arms[0].exited} passed)`);
  ok(cars.every((c) => ['Bike', 'Bus', 'Truck', 'Car'].includes(c.type)), 'new arrivals keep using the real types');
  const plain = new J({ seed: 41 }); plain.setArms([road(1, 40, 60, 20), null, null, null]);
  ok(plain.arms[0].cars.every((c) => c.type === 'Car'), 'without type information every vehicle is a car');
}

console.log(`Junction checks passed: ${pass}  failed: ${fail}`);
process.exit(fail ? 1 : 0);
