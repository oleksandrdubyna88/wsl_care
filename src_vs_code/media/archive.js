// The AI OS Care Archive page's script (plan §15s D6, D9, E10.S2a). Loaded from media/ by the static shell of
// src/panel/panelHtml.ts under a nonce-only CSP. It receives ONE kind of message — { type: 'view', view } built by the host's view
// model (src/archivePage/archiveViewModel.ts) — and builds the DOM from it with createElement and textContent ONLY: no innerHTML,
// no markup strings, nothing parsed, and NO ARITHMETIC — every figure arrives spelt; the page lays it out. The rendering of this
// page lives in this ONE file, so it can move into the shared webview kit (todo/PLAN_disk_health.md E18) as a whole.
// eslint.config.mjs refuses every HTML sink, timer and network call here.
//
// The choice of a side looks like the list of machines on the Logs page (media/machines.js, the same style rules), with two rows.
//
// It sends the host only its closed set (src/archivePage/archiveMessages.ts): ready, rendered, refresh, showPaths / hidePaths, side,
// expandMonth / collapseMonth / selectMonth with a month's INDEX and toggleEntry with an entry's INDEX — each with the view's
// generation (E10.S2b) — and the bare clearSelection and restore. Never a month name, an agent, a session path or an entry id: the
// selection a restore takes is the HOST's.
(function () {
  'use strict';

  const vscode = acquireVsCodeApi();
  const root = document.getElementById('archive');

  /** An element with optional text and data attributes. */
  function element(tag, textValue, data) {
    const node = document.createElement(tag);
    if (typeof textValue === 'string') {
      node.textContent = textValue;
    }
    for (const [key, value] of Object.entries(data || {})) {
      node.setAttribute('data-' + key, value);
    }
    return node;
  }

  /** A button that posts `message()` when pressed — and nothing while it is disabled, as a browser would not fire it. */
  function button(label, data, message) {
    const node = element('button', label, data);
    node.setAttribute('type', 'button');
    node.addEventListener('click', function () {
      if (!node.disabled) {
        vscode.postMessage(message());
      }
    });
    return node;
  }

  // The notice is the page's ONE live region and the SAME element for the page's whole life (as in logs.js): only its text
  // changes, so a screen reader announces the new sentence and nothing else.
  const notice = element('p', '', { notice: '', level: 'none' });
  notice.setAttribute('aria-live', 'polite');

  function updateNotice(view) {
    if (notice.textContent !== view.notice) {
      notice.textContent = view.notice;
    }
    notice.setAttribute('data-level', view.noticeLevel);
  }

  // ---- The side on the page. Both parts are built once and only their words and marks change, so a choice keeps the focus. ----

  const sideList = element('div', undefined, { part: 'machines' });
  const sideRows = new Map();
  const sideName = element('strong', '', { 'machine-name': '' });
  const sideKind = element('span', '', { kind: '' });
  const sideLine = element('p', '', { 'machine-line': '' });

  function newSideRow(side) {
    const row = button('', { machine: side.id }, function () { return { type: 'side', side: side.id }; });
    row.appendChild(element('strong', side.name, {}));
    row.appendChild(element('span', side.kind, { kind: '' }));
    sideRows.set(side.id, row);
    sideList.appendChild(row);
    return row;
  }

  function renderSide(view) {
    view.sides.forEach(function (side) {
      (sideRows.get(side.id) || newSideRow(side)).setAttribute('aria-pressed', side.selected ? 'true' : 'false');
    });
    sideName.textContent = view.side.name;
    sideKind.textContent = view.side.kind;
    sideLine.textContent = view.side.line;
    sideLine.setAttribute('title', view.side.line);
  }

  function pathsButton(view) {
    const node = button(view.pathsLabel, { action: 'paths' }, function () { return { type: view.pathsShown ? 'hidePaths' : 'showPaths' }; });
    node.setAttribute('aria-pressed', view.pathsShown ? 'true' : 'false');
    return node;
  }

  function header(view) {
    const top = element('header', undefined, { part: 'header' });
    top.appendChild(element('h1', view.heading, { heading: '' }));
    updateNotice(view);
    top.appendChild(notice);
    const tools = element('div', undefined, { part: 'tools' });
    const refresh = button('Refresh', { action: 'refresh' }, function () { return { type: 'refresh' }; });
    refresh.disabled = !view.refreshEnabled;
    tools.appendChild(refresh);
    tools.appendChild(pathsButton(view));
    top.appendChild(tools);
    return top;
  }

  function linePart(model) {
    const line = element('div', undefined, { line: model.id });
    // The label holds its ': ' separator INSIDE it, so textContent and copy-paste read 'Archive folder: /…' while the line stays two
    // flex items: the gap on screen is unchanged, and a space at the end of the label is not drawn.
    const label = element('span', model.label, { label: '' });
    label.appendChild(element('span', ': ', { 'label-separator': '' }));
    line.appendChild(label);
    line.appendChild(element('span', model.value, { value: '' }));
    return line;
  }

  function notesPart(notes) {
    const box = element('div', undefined, { notes: '' });
    notes.forEach(function (note) { box.appendChild(element('p', note, { note: '' })); });
    return box;
  }

  function summary(view) {
    const node = element('section', undefined, { block: 'summary', state: view.state });
    node.setAttribute('aria-label', 'The archive');
    view.lines.forEach(function (line) { node.appendChild(linePart(line)); });
    node.appendChild(notesPart(view.notes));
    return node;
  }

  function headerRow(headers) {
    const head = element('thead');
    const line = element('tr');
    headers.forEach(function (name) {
      const cell = element('th', name, { header: '' });
      cell.setAttribute('scope', 'col');
      line.appendChild(cell);
    });
    head.appendChild(line);
    return head;
  }

  /** A selectable entry's toggle (E10.S2b): pressed while it is selected; a row that cannot be restored has none. */
  function selectCell(row, generation) {
    const cell = element('td', undefined, { select: '' });
    if (row.selectable) {
      const toggle = button(row.selected ? 'Selected' : 'Select', { 'select-entry': String(row.index) }, function () {
        return { type: 'toggleEntry', index: row.index, generation: generation };
      });
      toggle.setAttribute('aria-pressed', row.selected ? 'true' : 'false');
      cell.appendChild(toggle);
    }
    return cell;
  }

  function entryRow(row, view) {
    const line = element('tr', undefined, { entry: '' });
    row.cells.forEach(function (value) { line.appendChild(element('td', value, { cell: '' })); });
    if (view.restorable) {
      line.appendChild(selectCell(row, view.generation));
    }
    return line;
  }

  function entriesTable(month, view) {
    const table = element('table', undefined, { entries: String(month.index) });
    table.appendChild(headerRow(view.headers));
    const body = element('tbody');
    month.rows.forEach(function (row) { body.appendChild(entryRow(row, view)); });
    table.appendChild(body);
    return table;
  }

  function monthButton(month, generation) {
    const node = button(month.expanded ? 'Hide entries' : 'Show entries', { month: String(month.index) }, function () {
      return { type: month.expanded ? 'collapseMonth' : 'expandMonth', index: month.index, generation: generation };
    });
    node.setAttribute('aria-expanded', month.expanded ? 'true' : 'false');
    return node;
  }

  function selectMonthButton(month, generation) {
    const node = button('Select month', { 'select-month': String(month.index) }, function () {
      return { type: 'selectMonth', index: month.index, generation: generation };
    });
    node.disabled = !month.selectEnabled;
    return node;
  }

  function monthPart(month, view) {
    const box = element('div', undefined, { 'month-of': String(month.index) });
    box.appendChild(element('h3', month.month, { title: '' }));
    box.appendChild(element('p', month.summary, { summary: '' }));
    box.appendChild(monthButton(month, view.generation));
    if (view.restorable) {
      box.appendChild(selectMonthButton(month, view.generation));
    }
    if (month.expanded) {
      box.appendChild(entriesTable(month, view));
    }
    return box;
  }

  function agentSection(agent, view) {
    const node = element('section', undefined, { agent: agent.agent });
    node.setAttribute('aria-label', agent.agent);
    node.appendChild(element('h2', agent.agent, { title: '' }));
    node.appendChild(element('p', agent.summary, { summary: '' }));
    agent.months.forEach(function (month) { node.appendChild(monthPart(month, view)); });
    return node;
  }

  /** The selection bar (E10.S2b): what is selected, the ceiling, Restore, Clear selection, and the restore line — the host's words. */
  function selectionBar(selection) {
    const bar = element('section', undefined, { block: 'selection' });
    bar.setAttribute('aria-label', 'Restore');
    bar.appendChild(element('p', selection.summary, { 'selection-summary': '' }));
    const restore = button('Restore', { action: 'restore' }, function () { return { type: 'restore' }; });
    restore.disabled = !selection.restoreEnabled;
    const clear = button('Clear selection', { action: 'clearSelection' }, function () { return { type: 'clearSelection' }; });
    clear.disabled = !selection.clearEnabled;
    bar.appendChild(restore);
    bar.appendChild(clear);
    bar.appendChild(element('p', selection.line, { 'restore-line': '', level: selection.lineLevel }));
    return bar;
  }

  function isObject(value) {
    return value !== null && typeof value === 'object';
  }

  /** Only a view message is rendered; anything else is ignored. */
  function isView(data) {
    return isObject(data) && data.type === 'view' && isArchiveView(data.view);
  }

  function hasLists(view) {
    return [view.agents, view.lines, view.notes, view.sides].every(Array.isArray);
  }

  function isArchiveView(view) {
    return isObject(view) && hasLists(view) && isObject(view.selection) && isObject(view.side);
  }

  function render(view) {
    const agents = view.agents.map(function (agent) { return agentSection(agent, view); });
    const bar = view.restorable && view.state === 'answered' ? [selectionBar(view.selection)] : [];
    renderSide(view);
    root.replaceChildren(header(view), summary(view), ...bar, ...agents);
    vscode.postMessage({ type: 'rendered', blocks: agents.length });
  }

  window.addEventListener('message', function (event) {
    if (isView(event.data)) {
      render(event.data.view);
    }
  });

  const choice = document.getElementById('machines');
  choice.appendChild(element('h2', 'Archive of', {}));
  choice.appendChild(sideList);
  const chosen = element('p', undefined, { part: 'chosen' });
  chosen.appendChild(sideName);
  chosen.appendChild(sideKind);
  document.getElementById('machine').appendChild(chosen);
  document.getElementById('machine').appendChild(sideLine);

  vscode.postMessage({ type: 'ready' });
})();
