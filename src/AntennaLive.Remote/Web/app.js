'use strict';

const $ = id => document.getElementById(id);
const cells = new Map();
let texts = {};
let online = false;
let shownGrid = '';
let polling = false;

function clock(ms) {
  const total = Math.ceil(Math.max(0, ms) / 1000);
  const minutes = Math.floor(total / 60);
  const seconds = String(total % 60).padStart(2, '0');
  return minutes < 60 ? `${minutes}:${seconds}` : `${Math.floor(minutes / 60)}:${String(minutes % 60).padStart(2, '0')}:${seconds}`;
}

const label = track => track.artist ? `${track.artist} - ${track.title}` : track.title;

// Une commande sans réponse n'est jamais renvoyée : un son ne doit pas partir deux fois ni en retard.
function send(path, body) {
  return fetch(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
    signal: AbortSignal.timeout(4000)
  });
}

function setOnline(value) {
  online = value;
  $('lost').hidden = value;
  for (const button of document.querySelectorAll('#grid button')) button.disabled = !value;
}

function show(paired) {
  $('pair').hidden = paired;
  $('remote').hidden = !paired;
}

async function command(path, cell) {
  if (!online) return;
  $('message').textContent = '';
  try {
    const response = await send(path, { row: cell.row, column: cell.column, mediaId: cell.mediaId });
    if (response.status === 429) $('message').textContent = texts.TooFast;
    else if (response.ok) {
      const { result } = await response.json();
      const names = { changed: 'Changed', late: 'Late', panic: 'Panic', refused: 'Refused' };
      if (names[result]) $('message').textContent = texts[names[result]];
    } else if (response.status !== 401) $('message').textContent = texts.Refused;
  } catch {
    setOnline(false);
  }
  poll();
}

function createCell(cell) {
  const root = document.createElement('div');
  root.className = 'cell';
  root.style.gridArea = `${cell.row + 1} / ${cell.column + 1}`;
  const press = document.createElement('button');
  press.type = 'button';
  press.className = 'press';
  const parts = {};
  for (const name of ['title', 'artist', 'time']) {
    parts[name] = document.createElement('span');
    parts[name].className = name;
    press.append(parts[name]);
  }
  const stop = document.createElement('button');
  stop.type = 'button';
  stop.className = 'stop';
  stop.textContent = texts.Stop;
  root.append(press, stop);
  const view = { root, press, stop, parts, cell };
  press.addEventListener('click', () => command('/api/press', view.cell));
  stop.addEventListener('click', () => command('/api/stop', view.cell));
  return view;
}

function renderPage(page) {
  $('pageName').textContent = page ? page.name : '';
  const note = !page ? texts.PageMissing : page.cells.length === 0 ? texts.PageEmpty : '';
  $('pageNote').textContent = note;
  $('pageNote').hidden = !note;
  const list = page ? page.cells : [];
  // La grille n'est refaite que si les cases changent : un appui en cours ne perd pas son bouton.
  const key = JSON.stringify([page && page.columns, list.map(c => [c.row, c.column, c.mediaId])]);
  if (key !== shownGrid) {
    shownGrid = key;
    cells.clear();
    $('grid').replaceChildren();
    if (page) $('grid').style.gridTemplateColumns = `repeat(${page.columns}, minmax(0, 1fr))`;
    for (const cell of list) {
      const view = createCell(cell);
      cells.set(`${cell.row},${cell.column}`, view);
      $('grid').append(view.root);
    }
  }
  for (const cell of list) {
    const view = cells.get(`${cell.row},${cell.column}`);
    view.cell = cell;
    view.root.style.setProperty('--cell', cell.color);
    view.root.classList.toggle('playing', cell.playing);
    view.stop.hidden = !cell.playing;
    view.parts.title.textContent = cell.title;
    view.parts.artist.textContent = cell.artist || '';
    view.parts.time.textContent = clock(cell.playing ? cell.remainingMs : cell.durationMs);
  }
}

function render(state) {
  const studio = state.studio;
  $('station').textContent = studio.station;
  $('clock').textContent = studio.clock;
  $('live').hidden = !studio.live;
  $('mic').hidden = studio.microphoneOpen !== true;
  $('rehearsal').hidden = !studio.rehearsal;
  $('current').textContent = studio.current ? label(studio.current) : texts.Nothing;
  $('remaining').textContent = studio.current && studio.current.remainingMs !== undefined
    ? clock(studio.current.remainingMs) + (studio.current.paused ? ` ${texts.Paused}` : '') : '';
  $('next').textContent = studio.next ? label(studio.next) : '';
  $('upcoming').replaceChildren(...(studio.upcoming.length ? studio.upcoming : [null]).map(row => {
    const item = document.createElement('li');
    if (!row) {
      item.className = 'muted';
      item.textContent = texts.NothingUpcoming;
      return item;
    }
    const title = document.createElement('span');
    title.className = 'title';
    if (row.badge) {
      const kind = document.createElement('span');
      kind.className = 'kind';
      kind.textContent = `${row.badge} `;
      title.append(kind);
    }
    title.append(label(row));
    const estimate = document.createElement('span');
    estimate.className = 'muted';
    estimate.textContent = row.estimate;
    const duration = document.createElement('span');
    duration.textContent = row.duration;
    item.append(estimate, title, duration);
    return item;
  }));
  renderPage(state.page);
}

async function poll() {
  if (polling) return;
  polling = true;
  try {
    const response = await fetch('/api/state', { signal: AbortSignal.timeout(3000) });
    if (response.status === 401) {
      show(false);
      setOnline(true);
    } else if (response.ok) {
      render(await response.json());
      show(true);
      setOnline(true);
    } else setOnline(false);
  } catch {
    setOnline(false);
  } finally {
    polling = false;
  }
}

async function start() {
  try {
    texts = await (await fetch('/texts.json')).json();
  } catch {
    setTimeout(start, 2000);
    return;
  }
  for (const element of document.querySelectorAll('[data-text]')) element.textContent = texts[element.dataset.text];
  document.title = `AntennaLive - ${texts.Title}`;
  document.documentElement.lang = texts.Lang;
  $('code').setAttribute('aria-label', texts.PairCode);
  $('pair').addEventListener('submit', async event => {
    event.preventDefault();
    $('pairError').textContent = '';
    try {
      const response = await send('/api/pair', { code: $('code').value });
      if (response.ok) await poll();
      else $('pairError').textContent = response.status === 429 ? texts.PairLocked : texts.PairWrong;
      $('code').value = '';
    } catch {
      setOnline(false);
    }
  });
  await poll();
  setInterval(poll, 1000);
}

start();
