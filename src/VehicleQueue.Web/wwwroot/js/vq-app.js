'use strict';

const ROUTES = [
  { id: 'network', label: 'Road & intersections', page: 'network' },
  { id: 'live', label: 'Live junction (4-way)', page: 'live' },
  { id: 'signals', label: 'Traffic signals', page: 'signals' },
  { id: 'density', label: 'Traffic density', page: 'density' },
  { id: 'queues', label: 'Vehicle queues', page: 'queues' },
  { id: 'search', label: 'Find a vehicle', page: 'search' },
  { id: 'generate', label: 'Vehicle generation', page: 'generate' },
  { id: 'history', label: 'Event history', page: 'history' },
];

function buildNav() {
  $('#nav').innerHTML = ROUTES.map((r) => r.group ? `<div class="group">${esc(r.group)}</div>` : `<a href="#/${r.id}" data-id="${r.id}">${esc(r.label)}</a>`).join('');
}

// Each navigation gets a number. A page that is still loading when the user moves on must not write its
// result or its error into the next page, so anything from an older navigation is ignored.
let navCount = 0;

async function route() {
  const nav = ++navCount;
  if (typeof stopLive === 'function') stopLive();
  const id = (location.hash.replace(/^#\//, '') || 'live').split('?')[0];
  const r = ROUTES.find((x) => x.id === id) || ROUTES[0];
  $$('#nav a').forEach((a) => a.classList.toggle('on', a.dataset.id === r.id));
  const main = $('#main');
  main.innerHTML = '<p class="loading">Loading...</p>';
  document.title = r.label + ' | Vehicle Queue Management';
  try {
    if (typeof Pages[r.page] !== 'function') throw new Error(`The page "${r.id}" is not loaded. Your browser is probably showing old files from another project on this address. Press Ctrl+F5, or open a private window.`);
    await Pages[r.page](main);
    if (nav !== navCount) return;
    main.focus({ preventScroll: true });
  } catch (e) {
    if (nav !== navCount) return;   // the user already went to another page
    main.innerHTML = `<div class="err-box"><b>Something went wrong.</b> ${esc(e.message)}</div><p><button id="retry">Try again</button></p>`;
    $('#retry').onclick = route;
  }
}

buildNav();
window.addEventListener('hashchange', route);
route();
