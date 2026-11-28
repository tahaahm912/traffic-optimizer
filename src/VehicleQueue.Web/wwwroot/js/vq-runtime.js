'use strict';

/* The junction clock, shared by every page.

   Before, the Live junction page made its own simulation each time it opened, so the animation speed, the signal phase and the cars
   all started again when you left the page and came back. Now there is one simulation for the whole site. It keeps running while
   you look at other pages, and the things you chose on the Live junction page (speed, play or pause, automatic generation and its
   interval, which road is on which arm) are remembered, both while you move between pages and after a reload.

   The signal module reads the lamp colours from this same clock, so the Live junction page and the Traffic signals page can never
   disagree. When a lamp changes colour the change is reported to the server, which keeps the switch counts and last-change times. */

const Runtime = (() => {
  const PREF_KEY = 'vq-prefs';
  const SPEEDS = [1, 2, 4, 8], EVERY = [3, 5, 10];
  const reduced = !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);

  // ---------- remembered choices ----------
  const prefs = { speed: 4, running: !reduced, auto: false, every: 5 };
  try {
    const saved = JSON.parse(localStorage.getItem(PREF_KEY) || 'null');
    if (saved && typeof saved === 'object') {
      if (SPEEDS.includes(saved.speed)) prefs.speed = saved.speed;
      if (typeof saved.running === 'boolean') prefs.running = saved.running;
      if (typeof saved.auto === 'boolean') prefs.auto = saved.auto;
      if (EVERY.includes(saved.every)) prefs.every = saved.every;
    }
  } catch { /* storage blocked or damaged: the values above still hold for this visit */ }
  const savePrefs = () => { try { localStorage.setItem(PREF_KEY, JSON.stringify(prefs)); } catch { /* ignore */ } };

  // which road stands on which arm (N, E, S, W)
  let mapping = [null, null, null, null];
  try { const saved = JSON.parse(localStorage.getItem(JN.KEY) || 'null'); if (Array.isArray(saved) && saved.length === 4) mapping = saved; } catch { /* ignore */ }

  const sim = new JunctionSim({ timeScale: prefs.speed, seed: Date.now() % 100000 });
  const handled = {};                 // emergency vehicle ids that already have an ambulance on screen
  const listeners = new Set();        // pages that want to hear about runtime events
  const frameHooks = new Set();       // pages that draw on every frame
  let typesByRoad = {};             // road id -> the types of the vehicles at the front of its real queue, front first
  let roads = [], lastState = null, started = false, readyPromise = null, raf = 0, last = 0;
  let offJunctionHold = false;

  const notify = (evt) => listeners.forEach((fn) => { try { fn(evt); } catch { /* a page failing must not stop the clock */ } });

  const roadById = (id) => roads.find((r) => r.id === id) || null;
  const armOfRoad = (roadId) => sim.arms.findIndex((a) => a.road && a.road.id === roadId);

  function cleanMapping() {
    const ids = roads.map((r) => r.id), used = [];
    mapping = mapping.map((id) => (ids.includes(id) && !used.includes(id) ? (used.push(id), id) : null));
    if (mapping.every((m) => m === null)) mapping = [0, 1, 2, 3].map((k) => (roads[k] ? roads[k].id : null));
  }
  const saveMapping = () => { try { localStorage.setItem(JN.KEY, JSON.stringify(mapping)); } catch { /* ignore */ } };

  function applyArms() {
    // each arm gets its road plus the types of the vehicles at the front of its real queue, so they are drawn as cars, bikes, buses and trucks
    sim.setArms(mapping.map((id) => { const rd = id === null ? null : roadById(id); return rd ? { ...rd, types: typesByRoad[rd.id] || [] } : null; }));
    applyControl(lastState && lastState.control);
  }

  /** The server's control mode (automatic or a manual hold) is carried out by the junction clock. */
  function applyControl(control) {
    if (control && lastState) lastState.control = control;
    offJunctionHold = false;
    if (!control || control.mode !== 'Manual') { sim.setManual(null); return; }
    if (control.holdRoadId === 0) { sim.setManual({ arm: null }); return; }
    const arm = armOfRoad(control.holdRoadId);
    if (arm >= 0) sim.setManual({ arm });
    else { sim.setManual(null); offJunctionHold = true; }
  }

  // ---------- reporting lamp colours to the server ----------
  const reported = {};                // roadId -> colour the server knows
  let reportTimer = 0, reportBackoff = 0, inflight = false;
  const cap = (s) => s.charAt(0).toUpperCase() + s.slice(1);

  function watchLamps() {
    for (let i = 0; i < roads.length; i++) {
      const road = roads[i], arm = armOfRoad(road.id);
      const now = arm >= 0 ? cap(sim.light(arm)) : 'Off';
      if (reported[road.id] !== now && !reportTimer && !inflight && Date.now() >= reportBackoff) reportTimer = setTimeout(flushReport, 250);
    }
  }
  async function flushReport() {
    reportTimer = 0;
    const states = [];
    for (let i = 0; i < roads.length; i++) {
      const arm = armOfRoad(roads[i].id);
      const now = arm >= 0 ? cap(sim.light(arm)) : 'Off';
      if (reported[roads[i].id] !== now) states.push({ roadId: roads[i].id, state: now });
    }
    if (!states.length) return;
    inflight = true;
    try {
      const r = await api('/signals/report', { method: 'POST', body: { states } });
      states.forEach((s) => { reported[s.roadId] = s.state; });
      notify({ type: 'signals', signals: r.signals });
    } catch { reportBackoff = Date.now() + 3000; }
    finally { inflight = false; }
  }

  // ---------- the clock ----------
  function frame(now) {
    const dt = last ? (now - last) / 1000 : 0; last = now;
    if (prefs.running) sim.update(dt);
    watchLamps();
    frameHooks.forEach((fn) => { try { fn(now); } catch { /* ignore */ } });
    raf = requestAnimationFrame(frame);
  }

  sim.onEvent = (ev) => {
    notify({ type: ev.type, arm: ev.arm });
    if (ev.type === 'cleared') {
      api('/emergency/clear', { method: 'POST' })
        .then((r) => { toast('The ambulance has passed. ' + r.message); notify({ type: 'emergency-cleared' }); })
        .catch(() => notify({ type: 'emergency-cleared' }));
    }
  };

  return {
    sim, prefs, SPEEDS, EVERY, reduced, handled,
    get roads() { return roads; },
    get state() { return lastState; },
    get mapping() { return mapping.slice(); },
    get offJunctionHold() { return offJunctionHold; },
    roadById, armOfRoad, applyArms, applyControl,

    /** Load the server state once and start the clock. Every page awaits this before it uses the junction. */
    ready() {
      if (!readyPromise) {
        readyPromise = api('/state').then((st) => {
          this.sync(st);
          if (!started) { started = true; raf = requestAnimationFrame(frame); }
          return this;
        }).catch((e) => { readyPromise = null; throw e; });
      }
      return readyPromise;
    },

    /** Give the junction the latest state from the server: roads, control mode, and any ambulance that has to be sent. */
    sync(st) {
      lastState = st; roads = st.roads;
      cleanMapping(); applyArms();
      const em = st.emergency;
      if (em && !handled[em.vehicleId]) {
        handled[em.vehicleId] = true;
        const arm = armOfRoad(em.roadId);
        if (arm >= 0) sim.dispatchAmbulance(arm);
      }
    },

    /** Tell the junction which vehicle types stand at the front of each road's queue (from /api/queues). */
    setQueueTypes(queues) {
      const first = Object.keys(typesByRoad).length === 0;
      typesByRoad = {};
      (queues || []).forEach((q) => { typesByRoad[q.roadId] = q.main.map((v) => v.type); });
      applyArms();
      // the arms were first filled before any queue was known, so the very first time they are filled again with the real types
      if (first) sim.arms.forEach((a) => { if (a.road && a.types.length) { a.cars = []; a.spawnCooldown = 0; sim.populate(a); } });
    },

    /** Put a road on an arm (or close the arm). A road is never on two arms, so the two swap. */
    setArm(i, id) {
      const other = id === null ? -1 : mapping.indexOf(id);
      if (other >= 0 && other !== i) mapping[other] = mapping[i];
      mapping[i] = id;
      saveMapping(); applyArms();
    },

    /** Carry out a switch command the server accepted ({type:'next'} or {type:'to', roadId}). */
    command(cmd) {
      if (!cmd) return true;
      if (cmd.type === 'next') return sim.requestNext();
      if (cmd.type === 'to') { const arm = armOfRoad(cmd.roadId); return arm >= 0 && sim.requestSwitch(arm); }
      return false;
    },

    setSpeed(v) { if (!SPEEDS.includes(v)) return; prefs.speed = v; sim.timeScale = v; savePrefs(); },
    setRunning(v) { prefs.running = !!v; savePrefs(); },
    setAuto(v) { prefs.auto = !!v; savePrefs(); },
    setEvery(v) { if (EVERY.includes(v)) { prefs.every = v; savePrefs(); } },

    subscribe(fn) { listeners.add(fn); return () => listeners.delete(fn); },
    onFrame(fn) { frameHooks.add(fn); return () => frameHooks.delete(fn); },
  };
})();
