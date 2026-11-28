/* Shared helpers. Everything the pages show comes from the C# API; nothing here makes up data. */
'use strict';

const $ = (sel, root = document) => root.querySelector(sel);
const $$ = (sel, root = document) => Array.from(root.querySelectorAll(sel));
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const fmt = (n, d = 1) => (n === null || n === undefined ? 'n/a' : Number(n).toLocaleString('en-US', { maximumFractionDigits: d, minimumFractionDigits: 0 }));

async function api(path, opts = {}) {
  const init = { method: opts.method || 'GET', headers: {} };
  if (opts.body !== undefined) { init.headers['content-type'] = 'application/json'; init.body = JSON.stringify(opts.body); }
  let res;
  try { res = await fetch('/api' + path, init); }
  catch { throw new Error('Cannot reach the server. Is the program still running?'); }
  const text = await res.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { /* not JSON */ }
  if (!res.ok) throw new Error((data && data.error) || `Request failed (${res.status}).`);
  return data;
}

function toast(message, kind = 'ok') {
  const box = $('#toasts');
  const el = document.createElement('div');
  el.className = 'toast' + (kind === 'err' ? ' err' : '');
  el.textContent = message;
  box.appendChild(el);
  setTimeout(() => el.remove(), kind === 'err' ? 6500 : 3500);
}

/** Run an API action, show its message, then redraw. Errors become a red toast. */
async function act(fn, after) {
  try {
    const r = await fn();
    if (r && r.message) toast(r.message);
    if (after) await after(r);
    return r;
  } catch (e) {
    toast(e.message, 'err');
    return null;
  }
}

function confirmBox(title, text, okLabel = 'Yes, continue', danger = false) {
  return new Promise((resolve) => {
    const m = $('#modal');
    m.innerHTML = `<div class="box" role="dialog" aria-modal="true" aria-labelledby="mt"><h2 id="mt">${esc(title)}</h2><p>${esc(text)}</p>
      <div class="row"><button id="mno">Cancel</button><button id="myes" class="${danger ? 'danger' : 'primary'}">${esc(okLabel)}</button></div></div>`;
    m.hidden = false;
    const done = (v) => { m.hidden = true; m.innerHTML = ''; document.removeEventListener('keydown', onKey); resolve(v); };
    const onKey = (e) => { if (e.key === 'Escape') done(false); };
    document.addEventListener('keydown', onKey);
    $('#mno').onclick = () => done(false);
    $('#myes').onclick = () => done(true);
    $('#mno').focus();
  });
}

const badge = (level) => `<span class="badge b-${esc(level)}">${esc(level)}</span>`;
const intOrNull = (el) => { const v = el.value.trim(); return v === '' ? null : parseInt(v, 10); };

function table(headers, rows, opts = {}) {
  const num = opts.num || [];
  return `<div class="scroll"><table><thead><tr>${headers.map((h, i) => `<th class="${num.includes(i) ? 'num' : ''}">${h}</th>`).join('')}</tr></thead>
    <tbody>${rows.map((r) => `<tr>${r.map((c, i) => `<td class="${num.includes(i) ? 'num' : ''}">${c}</td>`).join('')}</tr>`).join('')}</tbody></table></div>`;
}

function loadBar(percent, level) {
  const w = Math.max(0, Math.min(100, percent));
  return `<div class="bar ${esc(level)}" title="${percent}% of threshold"><span style="width:${w}%"></span></div>`;
}

/** Horizontal bars. items: [{label, value, text?}]. */
function barList(items, opts = {}) {
  const max = Math.max(1, ...items.map((i) => i.value));
  return `<div class="bars">${items.map((i) => `<div class="line"><span>${esc(i.label)}</span>
    <div class="bar ${i.cls || ''}"><span style="width:${(i.value / max) * 100}%"></span></div><span class="mono">${esc(i.text ?? i.value)}</span></div>`).join('')}</div>`;
}

/** Line chart for the road x time matrix. series: [{name, values}] */
function lineChart(series, xLabels) {
  const W = 640, H = 240, L = 40, R = 12, T = 12, B = 26;
  const all = series.flatMap((s) => s.values);
  const maxV = Math.max(1, ...all);
  const n = xLabels.length;
  const x = (i) => L + (n <= 1 ? (W - L - R) / 2 : (i * (W - L - R)) / (n - 1));
  const y = (v) => T + (H - T - B) * (1 - v / maxV);
  const colors = ['#1763d1', '#c03038', '#1f8a5b', '#a86200', '#7a3fc0', '#0e8a9a', '#c0407a', '#5a6b7a', '#8a5a1f', '#3f7fc0'];
  let svg = `<svg viewBox="0 0 ${W} ${H}" role="img" aria-label="Vehicles per road over time">`;
  for (let t = 0; t <= 4; t++) {
    const v = (maxV * t) / 4;
    svg += `<line class="ax" x1="${L}" x2="${W - R}" y1="${y(v)}" y2="${y(v)}"/><text x="${L - 6}" y="${y(v) + 4}" text-anchor="end">${Math.round(v)}</text>`;
  }
  xLabels.forEach((lab, i) => { svg += `<text x="${x(i)}" y="${H - 8}" text-anchor="middle">${esc(lab)}</text>`; });
  series.forEach((s, k) => {
    const c = colors[k % colors.length];
    const pts = s.values.map((v, i) => `${x(i)},${y(v)}`).join(' ');
    svg += `<polyline fill="none" stroke="${c}" stroke-width="2" points="${pts}"/>`;
    s.values.forEach((v, i) => { svg += `<circle cx="${x(i)}" cy="${y(v)}" r="3" fill="${c}"/>`; });
  });
  svg += '</svg>';
  const legend = `<div class="legend">${series.map((s, k) => `<span><i style="background:${colors[k % colors.length]}"></i>${esc(s.name)}</span>`).join('')}</div>`;
  return `<div class="chart">${svg}${legend}</div>`;
}

/** Array as boxes with their index underneath. */
function cellRow(values, opts = {}) {
  if (!values) return '';
  if (values.length === 0) return '<div class="cells"><span class="cell empty">empty</span></div>';
  const cap = opts.capacity || 0;
  let html = values.map((v, i) => `<span class="cell${opts.mark === i ? ' hi' : ''}">${esc(v)}<small>${i}</small></span>`).join('');
  for (let i = values.length; i < cap; i++) html += `<span class="cell empty">-<small>${i}</small></span>`;
  return `<div class="cells">${html}</div>`;
}

/** Linked list drawing from a server snapshot. */
function drawList(snap) {
  const type = snap.type || '';
  const doubly = type.startsWith('Doubly') || type.includes('doubly');
  const circular = type.startsWith('Circular');
  if (snap.count === 0) return `<div class="nodes"><span class="empty-list">HEAD points to nothing. The list is empty.</span></div>`;
  const arrow = doubly ? '&#8644;' : '&#8594;';
  const nodes = snap.nodes.map((n) => `<div class="node${n.emergency ? ' emg' : ''}">${n.head ? '<span class="tag">HEAD</span>' : ''}${n.tail ? '<span class="tag t">TAIL</span>' : ''}
      <b>${esc(n.id)}</b><br><span class="muted">${esc(n.text.split('|').slice(1).join(' | '))}</span></div>`);
  const body = nodes.join(`<span class="arrow" aria-hidden="true">${arrow}</span>`);
  const end = circular ? `<span class="arrow" aria-hidden="true">${arrow}</span><span class="ring">tail.next goes back to HEAD${type.includes('doubly') ? ', head.prev goes to TAIL' : ''}</span>`
    : `<span class="arrow" aria-hidden="true">&#8594;</span><span class="muted">NULL</span>`;
  const checks = [];
  checks.push(`<span class="badge ${snap.valid ? 'b-ok' : 'b-bad'}">${snap.valid ? 'all links correct' : 'LINKS BROKEN'}</span>`);
  if (snap.tailNextIsHead !== null && snap.tailNextIsHead !== undefined) checks.push(`<span class="badge ${snap.tailNextIsHead ? 'b-ok' : 'b-bad'}">tail.next is head: ${snap.tailNextIsHead}</span>`);
  if (snap.headPrevIsTail !== null && snap.headPrevIsTail !== undefined) checks.push(`<span class="badge ${snap.headPrevIsTail ? 'b-ok' : 'b-bad'}">head.prev is tail: ${snap.headPrevIsTail}</span>`);
  if (snap.tailNextIsNull !== null && snap.tailNextIsNull !== undefined) checks.push(`<span class="badge ${snap.tailNextIsNull ? 'b-ok' : 'b-bad'}">tail.next is null: ${snap.tailNextIsNull}</span>`);
  let extra = '';
  if (snap.backward) extra += `<div class="hint">Backward walk using Prev: ${esc(snap.backward.join(' , '))}</div>`;
  if (snap.wrap) extra += `<div class="hint">Walking ${snap.wrap.length} steps from the head wraps around: ${esc(snap.wrap.join(' , '))}</div>`;
  return `<div class="nodes">${body}${end}</div><div class="row" style="margin:.4rem 0">${checks.join('')}<span class="muted">${snap.count} node${snap.count === 1 ? '' : 's'}</span></div>${extra}`;
}

const LEVEL_COLOR = { LOW: 'var(--low)', MEDIUM: 'var(--med)', HIGH: 'var(--high)' };
const pageHead = (title, sub, right = '') => `<div class="head"><div><h1>${esc(title)}</h1><p>${sub}</p></div><div class="row">${right}</div></div>`;

const Pages = {};
