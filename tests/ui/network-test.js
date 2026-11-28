// Module 1 API/UI smoke test. Start the app with a disposable/empty data folder.
const { JSDOM, VirtualConsole } = require('jsdom');
const BASE = process.env.VQ_URL || 'http://localhost:5090/';
const ok = (c, m) => { if (!c) throw new Error('FAIL: ' + m); console.log('PASS: ' + m); };
const req = async (path, method = 'GET', body) => {
  const res = await fetch(new URL('/api' + path, BASE), { method, headers: body ? { 'content-type': 'application/json' } : {}, body: body ? JSON.stringify(body) : undefined });
  const data = await res.json(); if (!res.ok) throw new Error(data.error || `HTTP ${res.status}`); return data;
};
(async () => {
  const stamp = Date.now();
  const road = await req('/network/roads', 'POST', { name: 'Module Test Road ' + stamp, threshold: 50, lengthMeters: 1250 });
  const a = await req('/network/intersections', 'POST', { name: 'Module Test A ' + stamp, location: 'Test', notes: '' });
  const b = await req('/network/intersections', 'POST', { name: 'Module Test B ' + stamp, location: 'Test', notes: '' });
  const rid = road.road.id, aid = a.intersection.id, bid = b.intersection.id;
  try {
    await req(`/network/roads/${rid}/connection`, 'PUT', { fromIntersectionId: aid, toIntersectionId: bid, distanceKm: 1.25, weight: 2.5 });
    let route = await req(`/network/route?from=${aid}&to=${bid}`);
    ok(route.found && route.roads[0].id === rid && route.totalWeight === 2.5, 'weighted route is calculated');
    await req(`/network/roads/${rid}/block`, 'POST');
    route = await req(`/network/route?from=${aid}&to=${bid}`);
    ok(!route.found, 'blocked edge is excluded from route search');
    await req(`/network/roads/${rid}/unblock`, 'POST');
    const graph = await req('/network');
    ok(graph.edges.some(x => x.roadId === rid && x.distanceKm === 1.25), 'graph edge and distance are shown');
    const vc = new VirtualConsole();
    const dom = await JSDOM.fromURL(BASE, { runScripts: 'dangerously', resources: 'usable', virtualConsole: vc, beforeParse(w) { w.fetch = (u, o) => fetch(new URL(u, BASE), o); w.Element.prototype.scrollIntoView = function(){}; } });
    dom.window.location.hash = '#/network'; await new Promise(r => setTimeout(r, 700));
    ok(dom.window.document.querySelector('#rn-road-form') && dom.window.document.querySelector('#rn-route-run'), 'road and route management page renders');
    dom.window.close();
  } finally {
    await req(`/network/roads/${rid}`, 'DELETE');
    await req(`/network/intersections/${aid}`, 'DELETE');
    await req(`/network/intersections/${bid}`, 'DELETE');
  }
  console.log('Module 1 checks complete.');
})().catch(e => { console.error(e); process.exit(1); });
