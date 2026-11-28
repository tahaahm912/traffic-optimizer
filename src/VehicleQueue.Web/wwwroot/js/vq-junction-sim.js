/*
 * Four-way junction: movement and signal control. No DOM code here, so it can be tested on its own.
 *
 * Geometry (pixels). Every approach is described in its own frame: x runs toward the centre of the junction,
 * the centre is x = 0, and the crossing (the "box") spans x = -BOX .. +BOX. Cars keep to the LEFT of the road
 * (left-hand traffic, as in Pakistan), so the incoming lane is at y = -LANE and the outgoing lane at y = +LANE.
 * A car going straight through drives along its own x axis and leaves by the opposite arm. x is the FRONT bumper.
 *
 * Signals: "split phasing", one approach at a time, clockwise N, E, S, W. Each approach gets its road's green time
 * (its last seconds are yellow). A short all-red follows until the crossing is empty.
 *
 * Emergency priority: when an ambulance is on an approach, the approach that is green goes to yellow at once, the
 * crossing is cleared, and the ambulance's approach turns green. It stays green until the ambulance has passed
 * through the crossing, then the normal cycle carries on. Yellow and clearing are kept for safety, so it is
 * immediate but not instantaneous.
 *
 * Signal management hooks (added for the Traffic Signal Management module, they change nothing while this.manual is null):
 *   manual = { arm: i }     an operator holds approach i green (the green one first goes through yellow and all-red)
 *   manual = { arm: null }  an operator holds every approach red
 *   requestNext()           end the current green now (through yellow and all-red) and carry on with the cycle
 *   requestSwitch(i)        give approach i the next green
 * An ambulance still wins: while one is on the road the manual hold is suspended, then it carries on.
 */
(function (root) {
  'use strict';

  const ARM_LEN = 360;
  const BOX = 38;
  const LANE = 19;
  const STOP = -(BOX + 24);        // stop line, behind the zebra crossing
  const DIRS = ['N', 'E', 'S', 'W'];
  const CARS_AT_THRESHOLD = 6;     // a road at 100% of its threshold shows 6 cars (the arm only has room for about 7)
  const MIN_GAP = 7, ENTER_GAP = 14, ACCEL = 120, DECEL = 300;
  const CAR_LENGTHS = [30, 32, 34, 38, 46];
  const AMB_LEN = 44, AMB_SPEED = 130;
  // Real vehicle types. A road object may carry 'types': the types at the front of its real queue, front first.
  // Each type has its own length (pixels) and pace (bikes are nimble, buses and trucks are slower).
  const TYPE_SPEC = {
    Car: { lens: [30, 32, 34], pace: [0.92, 1.12] },
    Bike: { lens: [16, 18], pace: [1.0, 1.2] },
    Bus: { lens: [54], pace: [0.78, 0.9] },
    Truck: { lens: [46, 50], pace: [0.75, 0.88] },
  };
  const TYPE_COLORS = {
    Bike: ['#2e3a47', '#c0392b', '#1f6fb2', '#6b4f2a'],
    Bus: ['#1f9d63', '#e07a1f', '#2f6fd1', '#c9302c'],
    Truck: ['#c0392b', '#2a6fb0', '#e0a526', '#3d8b4a'],
  };
  const PALETTE = ['#d94f4f', '#3b82c4', '#e0a526', '#4aa36b', '#7a5cc4', '#d9dde3', '#2e3a47', '#c46a2e', '#2a9ea8'];
  const MIN_ALL_RED = 1.0, MIN_ALL_RED_EMERGENCY = 0.4, MAX_ALL_RED = 6, EMERGENCY_TAIL = 2;

  function makeRandom(seed) {
    let a = seed >>> 0;
    return function () {
      a = (a + 0x6D2B79F5) >>> 0;
      let t = a;
      t = Math.imul(t ^ (t >>> 15), t | 1);
      t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }

  class JunctionSim {
    constructor(opts) {
      const o = opts || {};
      this.timeScale = o.timeScale || 4;
      this.rand = makeRandom(o.seed === undefined ? 5 : o.seed);
      this.arms = DIRS.map((dir, index) => ({ dir, index, road: null, cars: [], amb: [], spawnCooldown: 0, exited: 0, ambulancesPassed: 0, target: 0, vmax: 100, types: [], typeCursor: 0 }));
      this.cur = { arm: 0, stage: 'green', t: 0 };
      this.pendingNext = null;
      this.manual = null;
      this.preemptArm = null;
      this.clock = 0;
      this.ambCounter = 0;
      this.events = [];
      this.onEvent = null;
    }

    static get ARM_LEN() { return ARM_LEN; }
    static get BOX() { return BOX; }
    static get LANE() { return LANE; }
    static get STOP() { return STOP; }
    static get MIN_GAP() { return MIN_GAP; }
    static get DIRS() { return DIRS; }

    emit(evt) {
      evt.clock = this.clock;
      this.events.push(evt);
      if (this.events.length > 300) this.events.shift();
      if (this.onEvent) this.onEvent(evt);
    }

    maxCars() { return Math.max(1, Math.floor((ARM_LEN - BOX - 4) / 43)); }

    targetFor(road) {
      if (!road || road.vehicles <= 0) return 0;
      return Math.max(1, Math.min(this.maxCars(), Math.round((road.loadPercent / 100) * CARS_AT_THRESHOLD)));
    }

    /** roads: array of 4 (N, E, S, W). Each is a road object from the API, or null for a closed arm. */
    setArms(roads) {
      for (let i = 0; i < 4; i++) {
        const arm = this.arms[i];
        const r = roads[i] || null;
        const changedRoad = (arm.road ? arm.road.id : null) !== (r ? r.id : null);
        arm.road = r ? { id: r.id, name: r.name, vehicles: r.vehicles, threshold: r.threshold, loadPercent: r.loadPercent, level: r.level, green: Math.max(1, r.currentGreen), yellow: r.yellow } : null;
        const types = r && Array.isArray(r.types) ? r.types.filter((t) => TYPE_SPEC[t]) : [];
        if (types.join(',') !== arm.types.join(',')) { arm.types = types; arm.typeCursor = 0; }
        arm.target = this.targetFor(arm.road);
        arm.vmax = arm.road ? 120 * (1 - 0.4 * Math.min(1, arm.road.loadPercent / 100)) : 100;
        if (changedRoad) { arm.cars = []; arm.amb = []; arm.spawnCooldown = 0; if (arm.road) this.populate(arm); }
        else while (arm.cars.length > arm.target && arm.cars[arm.cars.length - 1].x < STOP * 0.5) arm.cars.pop();
      }
      const act = this.activeArms();
      if (act.length && !act.includes(this.cur.arm)) { this.cur = { arm: act[0], stage: 'green', t: 0 }; }
    }

    activeArms() { return this.arms.filter((a) => a.road).map((a) => a.index); }

    nextActive(from, act) {
      for (let k = 1; k <= 4; k++) { const i = (from + k) % 4; if (act.includes(i)) return i; }
      return from;
    }

    /** A new vehicle. With a type ('Car', 'Bike', 'Bus', 'Truck') it gets that type's size, pace and colours; without one it is a plain car. */
    newCar(type) {
      if (!type || !TYPE_SPEC[type]) {
        return { x: 0, len: CAR_LENGTHS[Math.floor(this.rand() * CAR_LENGTHS.length)], v: 0, pace: 0.88 + this.rand() * 0.24, color: PALETTE[Math.floor(this.rand() * PALETTE.length)], type: 'Car' };
      }
      const spec = TYPE_SPEC[type], colors = TYPE_COLORS[type] || PALETTE;
      return {
        x: 0, len: spec.lens[Math.floor(this.rand() * spec.lens.length)], v: 0,
        pace: spec.pace[0] + this.rand() * (spec.pace[1] - spec.pace[0]), color: colors[Math.floor(this.rand() * colors.length)], type,
      };
    }

    /** The type of the next vehicle to show on an arm: the real queue's types in order, front first, then round again. */
    nextType(arm) {
      if (!arm.types || !arm.types.length) return undefined;
      const t = arm.types[arm.typeCursor % arm.types.length];
      arm.typeCursor++;
      return t;
    }

    populate(arm) {
      const n = arm.target;
      let x = STOP - 4;
      const slack = Math.max(0, ((ARM_LEN - BOX) * 0.8) / Math.max(1, n) - 43);
      arm.typeCursor = 0;
      for (let k = 0; k < n; k++) {
        const car = this.newCar(this.nextType(arm));
        car.x = x;
        if (car.x - car.len < -ARM_LEN + 10) break;
        arm.cars.push(car);
        x = car.x - car.len - MIN_GAP - slack * (0.3 + this.rand());
      }
    }

    // ---------- signals ----------
    greenLength(arm) { return arm.road ? arm.road.green : 1; }
    yellowLength(arm) {
      const y = arm.road && arm.road.yellow;
      if (y > 0) return Math.min(y, this.greenLength(arm) * 0.5);      // the signal's own yellow time (Traffic Signal Management)
      return Math.min(2, this.greenLength(arm) * 0.25);
    }
    greenPart(arm) { return Math.max(0.1, this.greenLength(arm) - this.yellowLength(arm)); }

    light(i) {
      const arm = this.arms[i];
      if (!arm.road) return 'off';
      if (this.cur.arm !== i) return 'red';
      return this.cur.stage === 'green' ? 'green' : this.cur.stage === 'yellow' ? 'yellow' : 'red';
    }

    inBox(c) { return c.x > -BOX && c.x - c.len < BOX; }

    boxBusy() {
      for (const arm of this.arms) {
        if (arm.cars.some((c) => this.inBox(c)) || arm.amb.some((c) => this.inBox(c))) return true;
      }
      return false;
    }

    foreignInBox(i) {
      for (const arm of this.arms) {
        if (arm.index === i) continue;
        if (arm.cars.some((c) => this.inBox(c)) || arm.amb.some((c) => this.inBox(c))) return true;
      }
      return false;
    }

    gateOpen(i) { return this.cur.arm === i && this.cur.stage === 'green' && !this.foreignInBox(i); }

    /** The approach of the earliest ambulance that has not yet passed through the crossing. */
    emergencyArm() {
      let best = null, bestTime = Infinity;
      for (const arm of this.arms) for (const a of arm.amb) if (!a.passed && a.spawned < bestTime) { bestTime = a.spawned; best = arm.index; }
      return best;
    }

    syncPreempt() {
      const want = this.emergencyArm();
      if (want === this.preemptArm) return;
      const prev = this.preemptArm;
      this.preemptArm = want;
      const cur = this.cur;
      if (want === null) {
        const arm = this.arms[cur.arm];
        if (cur.stage === 'green' && cur.arm === prev) cur.t = Math.max(0, this.greenPart(arm) - EMERGENCY_TAIL);
        if (cur.stage !== 'allred') this.pendingNext = null;
        this.emit({ type: 'cleared', arm: prev });
        return;
      }
      this.emit({ type: 'preempt', arm: want });
      // only remember a "next road" when the ambulance's road is not the one that already has (or is just finishing) the signal
      this.pendingNext = (cur.arm !== want || cur.stage === 'allred') ? want : null;
      if (cur.arm === want) { if (cur.stage === 'yellow') { cur.stage = 'green'; cur.t = 0; } }
      else if (cur.stage === 'green') { cur.stage = 'yellow'; cur.t = 0; }
    }

    /** The manual hold that is in force right now (an ambulance suspends it). */
    activeManual(act) {
      if (!this.manual || this.preemptArm !== null) return null;
      if (this.manual.arm !== null && !act.includes(this.manual.arm)) return null;
      return this.manual;
    }

    /** True while approach i is held green by an operator. */
    isHeld(i) { return !!this.manual && this.preemptArm === null && this.manual.arm === i && this.cur.arm === i && this.cur.stage === 'green'; }

    /** True while an operator holds the signals (one green or all red) and no ambulance has priority. */
    holdActive() { return !!this.manual && this.preemptArm === null; }

    setManual(m) {
      const was = this.manual;
      this.manual = m ? { arm: m.arm } : null;
      if (was && !this.manual) {                   // released: the green that was held starts a fresh green phase
        if (this.cur.stage === 'green') this.cur.t = 0;
        this.pendingNext = null;
      }
    }

    /** End the current green now. It goes through yellow and all-red, then the cycle carries on. */
    requestNext() {
      if (this.preemptArm !== null || this.manual || this.activeArms().length < 2) return false;
      if (this.cur.stage === 'green') { this.cur.stage = 'yellow'; this.cur.t = 0; }      // already yellow or all-red: the change is under way
      return true;
    }

    /** Give approach i the next green (automatic cycle only). */
    requestSwitch(i) {
      const act = this.activeArms();
      if (this.preemptArm !== null || this.manual || !act.includes(i) || act.length < 2) return false;
      if (this.cur.arm === i && this.cur.stage !== 'allred') return false;
      this.pendingNext = i;
      if (this.cur.stage === 'green' && this.cur.arm !== i) { this.cur.stage = 'yellow'; this.cur.t = 0; }
      return true;
    }

    stepPhase(h, act) {
      const cur = this.cur;
      if (!act.includes(cur.arm)) { cur.arm = act[0]; cur.stage = 'green'; cur.t = 0; }
      this.syncPreempt();
      const man = this.activeManual(act);
      if (man && man.arm !== null) {
        // steer the cycle toward the held approach: it is the "next" road unless it already has the signal
        this.pendingNext = (cur.arm !== man.arm || cur.stage === 'allred') ? man.arm : null;
        if (cur.arm === man.arm && cur.stage === 'yellow') { cur.stage = 'green'; cur.t = 0; }
      }
      cur.t += h;
      const arm = this.arms[cur.arm];
      if (cur.stage === 'green') {
        const part = this.greenPart(arm);
        if (this.preemptArm === cur.arm || act.length === 1 || (man && man.arm === cur.arm)) { if (cur.t > part) cur.t = part; }
        else if (man) { cur.stage = 'yellow'; cur.t = 0; }                    // the operator wants another signal, or all red
        else if (cur.t >= part) { cur.stage = 'yellow'; cur.t = 0; }
      } else if (cur.stage === 'yellow') {
        if (cur.t >= this.yellowLength(arm)) { cur.stage = 'allred'; cur.t = 0; }
      } else {
        if (man && man.arm === null) { cur.t = 0; return; }                    // all red, held
        const min = this.preemptArm !== null ? MIN_ALL_RED_EMERGENCY : MIN_ALL_RED;
        if ((cur.t >= min && !this.boxBusy()) || cur.t >= MAX_ALL_RED) {
          const next = this.pendingNext !== null && act.includes(this.pendingNext) ? this.pendingNext : this.nextActive(cur.arm, act);
          this.pendingNext = null;
          cur.arm = next; cur.stage = 'green'; cur.t = 0;
        }
      }
    }

    /** Seconds of green and yellow left for the approach that has the signal (Infinity while an emergency holds it). */
    secondsLeft(i) {
      const cur = this.cur, arm = this.arms[i];
      if (cur.arm !== i || !arm.road) return 0;
      if (this.preemptArm === i || this.isHeld(i)) return Infinity;
      if (cur.stage === 'green') return Math.max(0, this.greenPart(arm) - cur.t) + this.yellowLength(arm);
      if (cur.stage === 'yellow') return Math.max(0, this.yellowLength(arm) - cur.t);
      return 0;
    }

    /** Estimated seconds until this approach is green, or null while an emergency vehicle has priority elsewhere. */
    secondsUntilGreen(i) {
      const cur = this.cur, act = this.activeArms();
      if (!this.arms[i].road || !act.length) return null;
      if (this.light(i) === 'green') return 0;
      if (this.preemptArm !== null && this.preemptArm !== i) return null;
      if (this.holdActive() && this.manual.arm !== i) return null;                // an operator is holding the signals
      const curArm = this.arms[cur.arm];
      let t = cur.stage === 'green' ? this.greenPart(curArm) - cur.t + this.yellowLength(curArm) + MIN_ALL_RED
        : cur.stage === 'yellow' ? this.yellowLength(curArm) - cur.t + MIN_ALL_RED : Math.max(0, MIN_ALL_RED - cur.t);
      if (this.preemptArm === i || (this.holdActive() && this.manual.arm === i)) return Math.max(0, t);
      let k = this.nextActive(cur.arm, act);
      let guard = 0;
      while (k !== i && guard++ < 8) { t += this.greenLength(this.arms[k]) + MIN_ALL_RED; k = this.nextActive(k, act); }
      return Math.max(0, t);
    }

    // ---------- traffic ----------
    dispatchAmbulance(i) {
      const arm = this.arms[i];
      if (!arm || !arm.road) return null;
      const last = arm.amb[arm.amb.length - 1];
      if (last && last.x - last.len < -ARM_LEN + 60) return null;   // keep ambulances apart: the last one must have moved off the entrance
      const a = { x: -ARM_LEN, len: AMB_LEN, v: 90, id: ++this.ambCounter, spawned: this.clock, passed: false, emergency: true };
      arm.amb.push(a);
      return a;
    }

    visibleCars(arm) { return arm.cars.reduce((n, c) => n + (c.x > -ARM_LEN ? 1 : 0), 0); }

    moveList(list, arm, gate, vmax) {
      for (let k = 0; k < list.length; k++) {
        const c = list[k], ahead = k > 0 ? list[k - 1] : null;
        let maxFront = ahead ? ahead.x - ahead.len - MIN_GAP : Infinity;
        if (!gate && c.x <= STOP) maxFront = Math.min(maxFront, STOP - 2);
        {
          const room = maxFront - c.x;
          const wanted = Math.min(vmax * (c.pace || 1), Math.max(0, room) * 3);
          const dv = wanted - c.v;
          c.v += Math.max(-DECEL * this.h, Math.min(ACCEL * this.h, dv));
          let nx = c.x + c.v * this.h;
          if (nx > maxFront) { nx = Math.max(c.x, maxFront); c.v = Math.min(c.v, (nx - c.x) / this.h); }
          c.x = nx;
        }
      }
    }

    stepArm(arm, h) {
      this.h = h;
      const gate = this.gateOpen(arm.index);
      this.moveList(arm.cars, arm, gate, arm.vmax);
      this.moveList(arm.amb, arm, gate, AMB_SPEED);
      arm.amb.forEach((a) => { if (!a.passed && a.x - a.len > BOX + 2) { a.passed = true; arm.ambulancesPassed++; } });
      while (arm.cars.length && arm.cars[0].x - arm.cars[0].len > ARM_LEN) { arm.cars.shift(); arm.exited++; }
      while (arm.amb.length && arm.amb[0].x - arm.amb[0].len > ARM_LEN) arm.amb.shift();
      arm.spawnCooldown -= h;
      if (arm.cars.length < arm.target && arm.spawnCooldown <= 0) {
        const last = arm.cars[arm.cars.length - 1];
        if (!last || last.x - last.len > -ARM_LEN + ENTER_GAP) {
          const car = this.newCar(this.nextType(arm));
          car.x = -ARM_LEN; car.v = arm.vmax * 0.8;
          arm.cars.push(car);
          arm.spawnCooldown = 0.5 + this.rand() * 1.1;
        }
      }
    }

    step(h) {
      this.clock += h;
      const act = this.activeArms();
      if (act.length) this.stepPhase(h, act);
      for (const arm of this.arms) if (arm.road) this.stepArm(arm, h);
    }

    /** Advance by real seconds. Simulated time = real time x timeScale, in small steps so cars cannot pass through each other. */
    update(realSeconds) {
      const sim = Math.min(realSeconds, 0.25) * this.timeScale;
      const steps = Math.max(1, Math.ceil(sim / 0.03));
      for (let s = 0; s < steps; s++) this.step(sim / steps);
    }
  }

  root.JunctionSim = JunctionSim;
  if (typeof module !== 'undefined' && module.exports) module.exports = JunctionSim;
})(typeof window !== 'undefined' ? window : globalThis);
