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
  const SIGNS = { critical: '✕', unknown: '?' };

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

  // ---- The alerts of this PC, one line each, above the machines: they stay whatever machine is chosen. ----

  const strips = element('div', '', { part: 'alerts' });
  strips.setAttribute('role', 'alert');
  let stripsShown = '';
  // The check each alert comes from: newer with every read, also when its words are the same.
  let readAt = {};
  // The alerts that the person opened.
  const open = {};

  function enableButton(model) {
    const node = element('button', 'Enable', { 'gpu-action': 'enableGpu' });
    node.setAttribute('type', 'button');
    node.setAttribute('title', model.label);
    node.setAttribute('aria-label', model.label);
    node.disabled = !model.enabled;
    node.addEventListener('click', function () {
      if (!node.disabled) {
        vscode.postMessage({ type: 'enableGpu', index: model.index, readAt: readAt[model.index] });
      }
    });
    return node;
  }

  /** The short line, which opens the whole text in its place. */
  function opener(alert, details, place) {
    const node = element('button', '', { 'alert-line': '' });
    const show = function () {
      details.hidden = open[place] !== true;
      node.setAttribute('aria-expanded', details.hidden ? 'false' : 'true');
    };
    node.setAttribute('type', 'button');
    node.setAttribute('title', alert.details.join(' '));
    node.addEventListener('click', function () {
      open[place] = details.hidden;
      show();
    });
    show();
    return filled(node, [element('span', SIGNS[alert.level] + ' '), element('strong', 'This PC: '), element('span', alert.line)]);
  }

  function strip(alert, place) {
    const details = filled(element('div', '', { details: '' }), alert.details.map(function (text) { return element('p', text); }));
    const head = filled(element('div', '', { part: 'strip' }), [opener(alert, details, place)].concat(alert.button ? [enableButton(alert.button)] : []));
    return filled(element('div', '', { alert: '', level: alert.level }), [head, details]);
  }

  function wordsOf(alert) {
    return [alert.level, alert.line, alert.details, alert.button ? [alert.button.index, alert.button.label, alert.button.enabled] : []];
  }

  function updateAlerts(models) {
    readAt = Object.fromEntries(models.filter(function (alert) { return alert.button; }).map(function (alert) { return [alert.button.index, alert.button.readAt]; }));
    const words = JSON.stringify(models.map(wordsOf));
    if (words !== stripsShown) {
      stripsShown = words;
      strips.replaceChildren(...models.map(strip));
    }
  }

  // ---- What holds the chosen machine back, below its buttons, so they do not move. ----

  // The live region stays in the page and only its words change, so they are read one time; the next try changes every minute.
  const problem = element('div', '', { problem: '' });
  const words = element('p', '', { 'problem-words': '' });
  words.setAttribute('aria-live', 'polite');
  const next = element('p', '', { 'problem-next': '' });
  filled(problem, [words, next]);
  const repairs = element('div', '', { part: 'repairs' });

  function updateProblem(model) {
    if (words.textContent !== model.title + ' ' + model.text) {
      words.replaceChildren(element('strong', model.title), element('span', ' ' + model.text));
    }
    next.textContent = model.next;
    problem.hidden = model.title === '';
    problem.setAttribute('data-level', model.level);
  }

  function updateRepairs(view) {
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

  /** One line: a value with no room is cut, and its title has all of it. */
  function figureRow(figure) {
    const [label, value] = [element('th', figure.label, { label: '' }), element('td', figure.value, { value: '' })];
    label.setAttribute('scope', 'row');
    label.setAttribute('title', figure.label);
    value.setAttribute('title', figure.full || figure.value);
    return filled(element('tr', '', { row: figure.id, level: figure.level }), [label, value]);
  }

  function table(rows, data) {
    return filled(element('table', '', data), [filled(element('tbody', ''), rows)]);
  }

  /** The figures of the chosen machine: paler while they are old. */
  function figures(rows, old, kind) {
    return table(rows.map(figureRow), { figures: kind, old: old });
  }

  function section(title, id, children) {
    const node = element('section', '', { section: id });
    node.setAttribute('aria-label', title);
    return filled(node, [element('h2', title)].concat(children));
  }

  function totals(rows, old) {
    const head = filled(element('tr', ''), cells('th', ['', 'Runs', 'Cleanups', 'Freed']));
    return table([head].concat(rows.map(function (t) { return filled(element('tr', '', { totals: t.period }), cells('td', [t.period, t.runs, t.cleanups, t.freed])); })), { sums: '', old: old });
  }

  function cleanMessage(rowIds) {
    return { type: rowIds.length === 1 ? 'clean' : 'cleanSelected', rowIds: rowIds };
  }

  /** Two buttons at two places: *Stop* stands where *Clean…* does, for a run that blocks it. */
  function cleanupButtons(cleanup) {
    const check = button('Check now', { 'full-check': '' }, cleanup.check, { type: 'runFullCheck' });
    if (!cleanup.stop) {
      return [check, button('Clean…', { clean: cleanup.cleanRows.join(' ') }, cleanup.cleanRows.length > 0, cleanMessage(cleanup.cleanRows))];
    }
    const stop = button('Stop', { stop: String(cleanup.stop.index) }, true, { type: 'stop', index: cleanup.stop.index });
    stop.setAttribute('title', cleanup.stop.label);
    stop.setAttribute('aria-label', cleanup.stop.label);
    return [check, stop];
  }

  function controls(cleanup) {
    const state = element('p', cleanup.line, { 'cleanup-line': '' });
    state.setAttribute('title', cleanup.line);
    return [filled(element('div', '', { part: 'actions' }), cleanupButtons(cleanup)), state]
      .concat(cleanup.notes.map(function (note) { return element('p', note.sentence, { note: '', level: note.level }); }));
  }

  function sections(view) {
    const { cleanup, old } = view;
    const results = cleanup.results.map(function (r) { return element('p', r.sentence, { result: '', level: r.level }); });
    return [
      section('Now', 'now', [figures(view.figures, old, 'now')]),
      section('Cleanup', 'cleanup', [...results, figures(cleanup.past, old, 'past'), totals(cleanup.totals, old)]),
      ...(view.ofThisPc.length === 0 ? [] : [section('Only on this PC', 'thisPc', [figures(view.ofThisPc, old, 'now')])]),
    ];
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

  const [buttons, body] = [element('div', '', { part: 'controls' }), element('div', '', { part: 'figures' })];

  function render(view) {
    const held = focused();
    updateProblem(view.problem);
    updateRepairs(view);
    buttons.replaceChildren(...controls(view.cleanup));
    body.replaceChildren(...sections(view));
    const again = held === undefined ? undefined : buttonOf(held);
    if (again !== undefined) {
      again.focus({ preventScroll: true });
    }
    // The figures with an answer: the rows are there also before the first one.
    vscode.postMessage({ type: 'rendered', rows: view.figures.concat(view.ofThisPc).filter(function (figure) { return figure.level !== 'unknown'; }).length });
  }

  function isObject(value) {
    return value !== null && typeof value === 'object';
  }

  /** One message of the host's: what changed at one time comes together (src/panel/joinedPosts.ts). */
  function postsIn(data) {
    return isObject(data) && data.type === 'together' && Array.isArray(data.posts) ? data.posts : [data];
  }

  window.addEventListener('message', function (event) {
    postsIn(event.data).filter(function (post) { return isObject(post) && post.type === 'side'; }).forEach(function (post) {
      // The alerts compare their own words: a new check of the same card brings only a new time for the button.
      updateAlerts(post.view.alerts);
      const below = JSON.stringify(Object.assign({}, post.view, { alerts: [] }));
      if (below !== shown) {
        render(post.view);
        shown = below;
      }
    });
  });

  problem.hidden = true;
  alerts.replaceChildren(strips);
  root.replaceChildren(buttons, problem, repairs, body);
  vscode.postMessage({ type: 'ready' });
})();
