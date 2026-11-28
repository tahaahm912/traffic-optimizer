'use strict';

/* Drawing code for the four-way junction. Copied unchanged from the Traffic Flow Optimizer project (live junction page),
   so the junction, the signal heads and the ambulance look and move exactly the same.
   Each vehicle is drawn as its real type: car, bike, bus, truck, or the ambulance with flashing lights.
   Only the signal countdown labels know about the manual hold of the Traffic Signal Management module.
   Movement and signal rules are in junction-sim.js. */

let LiveCtl = null;
function stopLive() { if (LiveCtl) { LiveCtl.stop(); LiveCtl = null; } }

function liveTheme() {
  const cs = getComputedStyle(document.documentElement);
  const v = (n, f) => (cs.getPropertyValue(n) || '').trim() || f;
  const dark = window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches;
  return {
    panel: v('--panel', '#fff'), ink: v('--ink', '#18202a'), muted: v('--muted', '#5d6b7a'), line: v('--line', '#dde3ea'),
    LOW: v('--low', '#1f8a5b'), MEDIUM: v('--med', '#a86200'), HIGH: v('--high', '#c03038'), accent: v('--accent', '#1763d1'),
    asphalt: dark ? '#262d36' : '#4b5461', edge: dark ? '#6b7683' : '#e8ebef', grass: dark ? '#17201c' : '#e4efe6',
  };
}

function roundRect(ctx, x, y, w, h, r) {
  const rr = Math.min(r, w / 2, h / 2);
  ctx.beginPath();
  ctx.moveTo(x + rr, y); ctx.lineTo(x + w - rr, y); ctx.quadraticCurveTo(x + w, y, x + w, y + rr);
  ctx.lineTo(x + w, y + h - rr); ctx.quadraticCurveTo(x + w, y + h, x + w - rr, y + h);
  ctx.lineTo(x + rr, y + h); ctx.quadraticCurveTo(x, y + h, x, y + h - rr);
  ctx.lineTo(x, y + rr); ctx.quadraticCurveTo(x, y, x + rr, y); ctx.closePath();
}

/** Draw one vehicle in its approach frame: it drives toward +x, x is its front bumper, yc is the middle of its lane. */
function drawCar(ctx, car, yc, x0, t) {
  const len = car.len, x = x0 + car.x - len;
  const stopped = car.v < 6;
  if (car.emergency) {
    const y = yc - 10;
    ctx.fillStyle = '#f4f6f8'; roundRect(ctx, x, y, len, 20, 4); ctx.fill();
    ctx.fillStyle = '#d63a42'; ctx.fillRect(x + 2, yc - 2, len - 4, 4);
    ctx.fillStyle = '#d63a42'; ctx.fillRect(x + len * 0.42, yc - 6, 3, 12); ctx.fillRect(x + len * 0.42 - 4.5, yc - 1.5, 12, 3);
    const flash = Math.floor(t * 4) % 2 === 0;
    ctx.fillStyle = flash ? '#2f7bff' : '#ff3b45'; ctx.fillRect(x + len * 0.15, y - 3, 6, 4);
    ctx.fillStyle = flash ? '#ff3b45' : '#2f7bff'; ctx.fillRect(x + len * 0.15 + 8, y - 3, 6, 4);
    lights(ctx, x, y, len, 20, stopped);
    return;
  }
  switch (car.type) {
    case 'Bike': {
      // two wheels, a thin frame and a rider with a helmet
      ctx.fillStyle = '#1b1f24';
      roundRect(ctx, x, yc - 2.5, 6, 5, 2.5); ctx.fill();
      roundRect(ctx, x + len - 6, yc - 2.5, 6, 5, 2.5); ctx.fill();
      ctx.fillStyle = car.color; roundRect(ctx, x + 3, yc - 3, len - 6, 6, 3); ctx.fill();
      ctx.fillStyle = '#3a4350'; roundRect(ctx, x + len * 0.28, yc - 6, len * 0.36, 12, 4); ctx.fill();   // rider's shoulders
      ctx.beginPath(); ctx.arc(x + len * 0.52, yc, 3.6, 0, Math.PI * 2); ctx.fillStyle = car.color; ctx.fill();   // helmet
      ctx.fillStyle = '#ffe9a6'; ctx.fillRect(x + len - 2, yc - 1.5, 2, 3);
      ctx.fillStyle = stopped ? '#ff2d36' : '#7a1d22'; ctx.fillRect(x, yc - 1.5, 2, 3);
      return;
    }
    case 'Bus': {
      const y = yc - 11, h = 22;
      ctx.fillStyle = car.color; roundRect(ctx, x, y, len, h, 4); ctx.fill();
      ctx.fillStyle = 'rgba(255,255,255,.18)'; ctx.fillRect(x + 3, yc - 3, len - 6, 6);                     // roof stripe
      ctx.fillStyle = 'rgba(210,235,255,.85)';
      for (let wx = x + 5; wx < x + len - 10; wx += 8) { ctx.fillRect(wx, y + 1.5, 5, 3); ctx.fillRect(wx, y + h - 4.5, 5, 3); }   // side windows
      ctx.fillRect(x + len - 6, y + 3, 4, h - 6);                                                             // windscreen
      lights(ctx, x, y, len, h, stopped);
      return;
    }
    case 'Truck': {
      const y = yc - 11, h = 22, cab = Math.min(15, len * 0.3), box = len - cab - 2;
      ctx.fillStyle = '#d9cfb8'; roundRect(ctx, x, y, box, h, 2); ctx.fill();                                 // cargo box
      ctx.strokeStyle = 'rgba(0,0,0,.18)'; ctx.lineWidth = 1;
      for (let lx = x + 6; lx < x + box - 2; lx += 6) { ctx.beginPath(); ctx.moveTo(lx, y + 2); ctx.lineTo(lx, y + h - 2); ctx.stroke(); }
      ctx.fillStyle = car.color; roundRect(ctx, x + box + 2, y + 1, cab, h - 2, 4); ctx.fill();               // cab
      ctx.fillStyle = 'rgba(210,235,255,.85)'; ctx.fillRect(x + len - 5, y + 4, 3, h - 8);                    // windscreen
      lights(ctx, x, y, len, h, stopped);
      return;
    }
    default: {
      const y = yc - 10;
      ctx.fillStyle = car.color; roundRect(ctx, x, y, len, 20, 5); ctx.fill();
      ctx.fillStyle = 'rgba(255,255,255,.55)';
      roundRect(ctx, x + len * 0.58, y + 3, len * 0.2, 14, 2); ctx.fill();
      roundRect(ctx, x + len * 0.18, y + 3, len * 0.2, 14, 2); ctx.fill();
      lights(ctx, x, y, len, 20, stopped);
    }
  }
}

function lights(ctx, x, y, len, h, stopped) {
  ctx.fillStyle = '#ffe9a6'; ctx.fillRect(x + len - 3, y + 3, 3, 4); ctx.fillRect(x + len - 3, y + h - 7, 3, 4);       // headlights
  ctx.fillStyle = stopped ? '#ff2d36' : '#7a1d22'; ctx.fillRect(x, y + 3, 2.5, 4); ctx.fillRect(x, y + h - 7, 2.5, 4); // brake lights
}

const JN = {
  ANGLE: [90, 180, 270, 0].map((d) => (d * Math.PI) / 180),   // approach frames for N, E, S, W
  NAMES: ['North', 'East', 'South', 'West'],
  KEY: 'tfo-junction-arms',
};

function jnGlobal(i, lx, ly, cx, cy) {
  const a = JN.ANGLE[i];
  return [cx + lx * Math.cos(a) - ly * Math.sin(a), cy + lx * Math.sin(a) + ly * Math.cos(a)];
}

function drawJunction(ctx, sim, S, t, th) {
  const L = JunctionSim.ARM_LEN, B = JunctionSim.BOX, LANE = JunctionSim.LANE, STOP = JunctionSim.STOP;
  const cx = S / 2, cy = S / 2;
  ctx.clearRect(0, 0, S, S);
  ctx.fillStyle = th.grass; ctx.fillRect(0, 0, S, S);
  ctx.fillStyle = th.asphalt; ctx.fillRect(cx - B, 0, 2 * B, S); ctx.fillRect(0, cy - B, S, 2 * B);

  sim.arms.forEach((arm, i) => {
    ctx.save(); ctx.translate(cx, cy); ctx.rotate(JN.ANGLE[i]);
    // kerbs and centre line
    ctx.strokeStyle = th.edge; ctx.lineWidth = 2;
    ctx.beginPath(); ctx.moveTo(-L, -B); ctx.lineTo(-B, -B); ctx.moveTo(-L, B); ctx.lineTo(-B, B); ctx.stroke();
    ctx.setLineDash([18, 14]); ctx.strokeStyle = 'rgba(255,255,255,.55)'; ctx.lineWidth = 2;
    ctx.beginPath(); ctx.moveTo(-L, 0); ctx.lineTo(STOP - 6, 0); ctx.stroke(); ctx.setLineDash([]);
    // zebra crossing and stop line
    ctx.fillStyle = 'rgba(255,255,255,.85)';
    for (let y = -B + 5; y < B - 8; y += 11) ctx.fillRect(-B - 20, y, 14, 6);
    ctx.fillRect(STOP, -B, 4, B);
    if (arm.road) {
      arm.cars.forEach((c) => drawCar(ctx, c, -LANE, 0, t));
      arm.amb.forEach((a) => drawCar(ctx, a, 0, 0, t));
    } else {
      ctx.fillStyle = 'rgba(30,35,42,.55)'; ctx.fillRect(-L, -B, L - B, 2 * B);
      ctx.fillStyle = '#f0f2f5'; for (let x = -L + 10; x < -B - 20; x += 40) { ctx.save(); ctx.translate(x, 0); ctx.rotate(-0.5); ctx.fillRect(-4, -B, 8, 2 * B); ctx.restore(); }
    }
    ctx.restore();
  });

  // signal heads stand on the kerb at each stop line; text is drawn upright
  sim.arms.forEach((arm, i) => {
    if (!arm.road) return;
    const [hx, hy] = jnGlobal(i, STOP + 8, -B - 16, cx, cy);
    ctx.fillStyle = '#6b7480'; ctx.fillRect(hx - 1.5, hy + 22, 3, 12);
    ctx.fillStyle = '#16191e'; roundRect(ctx, hx - 9, hy - 24, 18, 48, 6); ctx.fill();
    const on = sim.light(i), emergency = sim.preemptArm === i && on === 'green';
    [['red', hy - 13], ['yellow', hy], ['green', hy + 13]].forEach(([name, y]) => {
      ctx.beginPath(); ctx.arc(hx, y, 5.5, 0, Math.PI * 2);
      ctx.fillStyle = name === on ? { red: '#ff4650', yellow: '#ffc233', green: '#35d27a' }[name] : { red: '#47232a', yellow: '#463f23', green: '#1f3a2b' }[name];
      ctx.fill();
    });
    // countdown text sits on the grass beside the head, away from the road, with an outline so it stays readable
    const ox = Math.sin(JN.ANGLE[i]), oy = -Math.cos(JN.ANGLE[i]);          // direction pointing away from the road
    const horizontal = Math.abs(ox) > 0.5;
    const tx = horizontal ? hx + ox * 18 : hx, ty = horizontal ? hy + 4 : hy + oy * 38 + (oy > 0 ? 4 : 0);
    let label;
    if (emergency) label = 'EMERGENCY';
    else if (sim.isHeld(i)) label = 'HELD GREEN';
    else if (on === 'green' || on === 'yellow') label = Math.ceil(sim.secondsLeft(i)) + 's left';
    else { const w = sim.secondsUntilGreen(i); label = w === null ? (sim.holdActive() ? 'manual hold' : 'after ambulance') : 'green in ' + Math.ceil(w) + 's'; }
    ctx.textAlign = horizontal ? (ox > 0 ? 'left' : 'right') : 'center';
    ctx.font = '600 13px system-ui, sans-serif'; ctx.lineJoin = 'round'; ctx.lineWidth = 4; ctx.strokeStyle = th.grass;
    ctx.strokeText(label, tx, ty); ctx.fillStyle = emergency ? '#c0262e' : th.ink; ctx.fillText(label, tx, ty);
  });

  // road labels near the far end of each approach
  sim.arms.forEach((arm, i) => {
    const [px, py] = jnGlobal(i, -L + 92, 0, cx, cy);
    const w = 168, h = 54;
    ctx.fillStyle = th.panel; ctx.globalAlpha = 0.92; roundRect(ctx, px - w / 2, py - h / 2, w, h, 10); ctx.fill(); ctx.globalAlpha = 1;
    ctx.strokeStyle = th.line; ctx.lineWidth = 1; roundRect(ctx, px - w / 2, py - h / 2, w, h, 10); ctx.stroke();
    ctx.textAlign = 'center';
    ctx.fillStyle = th.ink; ctx.font = '600 13px system-ui, sans-serif';
    ctx.fillText(`${JN.NAMES[i]}: ${arm.road ? arm.road.name : 'closed'}`, px, py - 12);
    if (arm.road) {
      ctx.font = '12px system-ui, sans-serif'; ctx.fillStyle = th.muted;
      ctx.fillText(`${arm.road.vehicles} of ${arm.road.threshold} vehicles`, px, py + 3);
      ctx.fillStyle = th[arm.road.level] || th.ink; ctx.font = '600 12px system-ui, sans-serif';
      ctx.fillText(`${arm.road.level} ${arm.road.loadPercent}%  |  ${sim.visibleCars(arm)} drawn`, px, py + 18);
    }
  });

  if (sim.preemptArm !== null) {
    const arm = sim.arms[sim.preemptArm];
    const flash = Math.floor(t * 3) % 2 === 0;
    ctx.fillStyle = flash ? '#d63a42' : '#9c2a31'; roundRect(ctx, S / 2 - 330, 8, 660, 34, 8); ctx.fill();
    ctx.fillStyle = '#fff'; ctx.font = '600 14px system-ui, sans-serif'; ctx.textAlign = 'center';
    ctx.fillText(`EMERGENCY: ambulance from the ${JN.NAMES[sim.preemptArm].toLowerCase()}. ${arm.road.name} gets green, the others wait.`, S / 2, 30);
  }
}
