// The side panel's script. It receives { type: 'side', view } (src/side/sideView.ts), every value spelt by the host, and builds
// the DOM with createElement and textContent only. It sends the closed set of src/panel/messages.ts: an action's id, the row
// ids that the host gave it, or an index of the host's.
(function () {
  'use strict';

  const vscode = globalThis.wslCareApi || (globalThis.wslCareApi = acquireVsCodeApi());
  const alerts = document.getElementById('alerts');
  const root = document.getElementById('side');
  // The view on the page, as text. The host posts on every change of anything; an equal view is not drawn again.
  let shown = '';
  // The buttons that a render replaces: the name in `dataset`, and the attribute. Name and value say which action it is, so the
  // focus never comes to another action. (The graphics card's buttons are replaced only when its alert changes.)
  const HELD = { fullCheck: 'full-check', clean: 'clean', stop: 'stop', action: 'action' };

  function element(tag, text, data) {
    const node = document.createElement(tag);
    node.textContent = text;
    Object.entries(data || {}).forEach(function (entry) { node.setAttribute('data-' + entry[0], entry[1]); });
    return node;
  }

  function filled(node, children) {
    children.forEach(function (child) { node.appendChild(child); });
    return node;
  }

  function button(label, data, enabled, message) {
    const node = element('button', label, data);
    node.setAttribute('type', 'button');
    node.disabled = !enabled;
    node.addEventListener('click', function () {
      if (!node.disabled) {
        vscode.postMessage(message);
      }
    });
    return node;
  }

  /** A paragraph, or nothing for an empty text. */
  function line(text, data) {
    return text === '' ? [] : [element('p', text, data)];
  }

  // ---- What needs the person. The two live regions stay in the page: only their content changes, so each is read one time. ----

  const gpu = element('div', '', { 'gpu-alerts': '' });
  gpu.setAttribute('role', 'alert');
  const notice = element('p', '', { notice: '' });
  notice.setAttribute('aria-live', 'polite');
  const repairs = element('div', '', { part: 'repairs' });
  let gpuShown = '';

  function gpuButton(model) {
    return button(model.label, { 'gpu-action': 'enableGpu' }, model.enabled, { type: 'enableGpu', index: model.index, readAt: model.readAt });
  }

  function gpuAlert(alert) {
    const words = line(alert.line, { 'gpu-line': '' }).concat(line(alert.fix), line(alert.consequence || ''), line(alert.engine || ''));
    return filled(element('div', '', { 'gpu-alert': '', level: alert.level }), alert.button ? words.concat(gpuButton(alert.button)) : words);
  }

  function updateAlerts(view) {
    const shown = JSON.stringify(view.gpu.alerts);
    if (shown !== gpuShown) {
      gpuShown = shown;
      gpu.replaceChildren(...view.gpu.alerts.map(gpuAlert));
    }
    if (notice.textContent !== view.notice) {
      notice.textContent = view.notice;
    }
    notice.setAttribute('data-level', view.noticeLevel);
    const reminders = view.reminders.map(function (r) { return element('p', r.text, { reminder: r.id, level: 'warn' }); });
    repairs.replaceChildren(...reminders, ...view.actions.map(function (a) { return button(a.label, { action: a.id }, true, { type: a.id }); }));
  }

  // ---- The figures and the cleanup. ----

  function cells(kind, values) {
    return values.map(function (value, i) {
      const cell = element(i === 0 ? 'th' : kind, value);
      cell.setAttribute('scope', kind === 'th' ? 'col' : 'row');
      return cell;
    });
  }

  function figureRow(figure) {
    const label = element('th', figure.label, { label: '' });
    label.setAttribute('scope', 'row');
    return filled(element('tr', '', { row: figure.id, level: figure.level }), [label, element('td', figure.value, { value: '' })]);
  }

  function table(rows, data) {
    return filled(element('table', '', data), [filled(element('tbody', ''), rows)]);
  }

  function section(title, id, children) {
    const node = element('section', '', { section: id });
    node.setAttribute('aria-label', title);
    return filled(node, [element('h2', title)].concat(children));
  }

  function totals(cleanup) {
    const head = filled(element('tr', ''), cells('th', ['', 'Runs', 'Cleanups', 'Freed']));
    return table([head].concat(cleanup.totals.map(function (t) { return filled(element('tr', '', { totals: t.period }), cells('td', [t.period, t.runs, t.cleanups, t.freed])); })), { items: '' });
  }

  function cleanMessage(rowIds) {
    return { type: rowIds.length === 1 ? 'clean' : 'cleanSelected', rowIds: rowIds };
  }

  function cleanupButtons(cleanup) {
    const stop = cleanup.stop ? [button(cleanup.stop.label, { stop: String(cleanup.stop.index) }, true, { type: 'stop', index: cleanup.stop.index })] : [];
    return filled(element('div', '', { part: 'actions' }), [
      button('Check now', { 'full-check': '' }, cleanup.check, { type: 'runFullCheck' }),
      button('Clean…', { clean: cleanup.cleanRows.join(' ') }, cleanup.cleanRows.length > 0, cleanMessage(cleanup.cleanRows)),
    ].concat(stop));
  }

  function cleanupSection(cleanup) {
    const past = [{ id: 'lastCheck', label: 'Last check', value: cleanup.lastCheck }, { id: 'lastCleanup', label: 'Last cleanup', value: cleanup.lastCleanup }];
    const results = cleanup.results.map(function (r) { return element('p', r.sentence, { result: '', level: r.level }); });
    return section('Cleanup', 'cleanup', line(cleanup.state, { 'cleanup-state': '', level: cleanup.stateLevel }).concat(
      line(cleanup.reason, { 'cleanup-reason': '' }), [cleanupButtons(cleanup)], line(cleanup.stopText), line(cleanup.cleanNote, { 'clean-note': '' }),
      results, [table(past.map(function (row) { return figureRow({ id: row.id, label: row.label, value: row.value, level: 'none' }); })), totals(cleanup)]));
  }

  /** The button that has the focus, as its name and value, or undefined. A render replaces the buttons, and the focus must stay; a page
   * that the person has left (the editor has the focus) must not take it back. */
  function focused() {
    const data = document.activeElement === null || !document.hasFocus() ? {} : document.activeElement.dataset;
    const key = Object.keys(HELD).find(function (name) { return typeof data[name] === 'string'; });
    return key === undefined ? undefined : { key: key, value: data[key] };
  }

  function buttonOf(held) {
    return Array.from(document.body.querySelectorAll('[data-' + HELD[held.key] + ']')).find(function (node) { return node.dataset[held.key] === held.value; });
  }

  function render(view) {
    const held = focused();
    updateAlerts(view);
    const now = view.figures.length === 0 ? [] : [section('Now', 'now', [table(view.figures.map(figureRow))])];
    root.replaceChildren(...now, cleanupSection(view.cleanup));
    const again = held === undefined ? undefined : buttonOf(held);
    if (again !== undefined) {
      again.focus({ preventScroll: true });
    }
    vscode.postMessage({ type: 'rendered', rows: view.figures.length });
    shown = JSON.stringify(view);
  }

  function isObject(value) {
    return value !== null && typeof value === 'object';
  }

  window.addEventListener('message', function (event) {
    if (isObject(event.data) && event.data.type === 'side' && JSON.stringify(event.data.view) !== shown) {
      render(event.data.view);
    }
  });

  alerts.replaceChildren(gpu, notice, repairs);
  vscode.postMessage({ type: 'ready' });
})();
