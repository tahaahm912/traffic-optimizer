'use strict';

/* Small helpers shared by the pages: road drop-down, the "add a vehicle" form, and the queue chips. */

const roadOptions = (roads, sel) => roads.map((r) => `<option value="${r.id}" ${r.id === sel ? 'selected' : ''}>R${r.id} ${esc(r.name)}</option>`).join('');
const VEHICLE_TYPES = ['Car', 'Bike', 'Bus', 'Truck', 'Ambulance'];
/** A small coloured dot for each vehicle type, used in chips, tables and the legend (the colours are in vq-app.css). */
const typeIcon = (t) => `<span class="tdot t-${esc(t)}" aria-hidden="true"></span>`;
const typeLabel = (t) => `${typeIcon(t)}${esc(t)}`;
/** Road number and name for an id, e.g. 'R4 Canal Road'. */
const roadName = (roads, id) => { const r = roads.find((x) => x.id === id); return r ? `R${r.id} ${esc(r.name)}` : 'R' + id; };
const laneName = (l) => (l === 'Emergency' ? 'Emergency lane' : 'Main lane');

/** The "add a vehicle" form. p is an id prefix so the form can appear on more than one page. */
function vehicleForm(p, roads, selectedRoad) {
  return `<div class="row">
    <label>Vehicle ID<input id="${p}-id" type="text" placeholder="blank = automatic"></label>
    <label>Type<select id="${p}-type">${VEHICLE_TYPES.map((t) => `<option>${t}</option>`).join('')}</select></label>
    <label>Road<select id="${p}-road">${roadOptions(roads, selectedRoad)}</select></label>
    <label>Lane<select id="${p}-lane"><option value="">Automatic</option><option value="Main">Main lane</option><option value="Emergency">Emergency lane (centre)</option></select></label>
    <label>Waiting (s)<input id="${p}-wait" type="number" min="0" value="0"></label>
    <label>Join at<select id="${p}-where"><option value="back">Back of the queue</option><option value="front">Front of the queue</option></select></label>
    <label class="check"><input id="${p}-em" type="checkbox"> Emergency</label>
    <button id="${p}-go" class="primary">Add vehicle</button></div>`;
}

/** Ticking Emergency or choosing Ambulance should agree with each other. */
function wireVehicleForm(p) {
  const type = $('#' + p + '-type'), em = $('#' + p + '-em');
  type.onchange = () => { em.checked = type.value === 'Ambulance'; };
  em.onchange = () => { if (em.checked) type.value = 'Ambulance'; else if (type.value === 'Ambulance') type.value = 'Car'; };
}

function readVehicleForm(p) {
  return {
    vehicleId: $('#' + p + '-id').value.trim(), type: $('#' + p + '-type').value, roadId: +$('#' + p + '-road').value,
    lane: $('#' + p + '-lane').value, wait: parseInt($('#' + p + '-wait').value, 10) || 0,
    emergency: $('#' + p + '-em').checked, where: $('#' + p + '-where').value,
  };
}

/** One vehicle as a small chip: ID, type and how long it has waited. */
const chip = (v) => `<span class="vchip t-${esc(v.type)}${v.emergency ? ' emg' : ''}" title="${esc(v.vehicleId)}: ${esc(v.type)}, waiting ${v.wait}s, position ${v.position}">${typeIcon(v.type)}<b>${esc(v.vehicleId)}</b> <small>${esc(v.type)} ${v.wait}s</small></span>`;

const STATUS_CLASS = { Waiting: 'b-ok', Passed: 'b-info', Removed: 'b-warn' };
const statusBadge = (s) => `<span class="badge ${STATUS_CLASS[s] || ''}">${esc(s === 'Passed' ? 'Passed junction' : s)}</span>`;
/** A vehicle ID that opens the vehicle on the search page. */
const vehicleLink = (id) => `<a href="#/search?id=${encodeURIComponent(id)}"><b>${esc(id)}</b></a>`;

/** Dialog to change a waiting vehicle's type and road. Resolves with { type, roadId } or null when cancelled. */
function editVehicleBox(v, roads) {
  return new Promise((resolve) => {
    const m = $('#modal');
    const types = v.emergency ? VEHICLE_TYPES.filter((t) => t === 'Ambulance') : VEHICLE_TYPES.filter((t) => t !== 'Ambulance');
    m.innerHTML = `<div class="box" role="dialog" aria-modal="true" aria-labelledby="mt"><h2 id="mt">Change vehicle ${esc(v.vehicleId)}</h2>
      <p class="hint">Moving it to another road puts it at the back of that road's ${v.emergency ? 'emergency lane' : 'queue'}. It keeps its waiting time.${v.emergency ? ' An emergency vehicle stays an Ambulance.' : ' To make it an emergency vehicle, remove it and add it again as an Ambulance.'}</p>
      <div class="row"><label>Type<select id="ev-type">${types.map((t) => `<option ${t === v.type ? 'selected' : ''}>${t}</option>`).join('')}</select></label>
      <label>Road<select id="ev-road">${roadOptions(roads, v.roadId)}</select></label></div>
      <div class="row" style="margin-top:.8rem"><button id="mno">Cancel</button><button id="myes" class="primary">Save changes</button></div></div>`;
    m.hidden = false;
    const done = (val) => { m.hidden = true; m.innerHTML = ''; document.removeEventListener('keydown', onKey); resolve(val); };
    const onKey = (e) => { if (e.key === 'Escape') done(null); };
    document.addEventListener('keydown', onKey);
    $('#mno').onclick = () => done(null);
    $('#myes').onclick = () => {
      const body = {};
      if ($('#ev-type').value !== v.type) body.type = $('#ev-type').value;
      if (+$('#ev-road').value !== v.roadId) body.roadId = +$('#ev-road').value;
      done(body);
    };
    $('#ev-type').focus();
  });
}
