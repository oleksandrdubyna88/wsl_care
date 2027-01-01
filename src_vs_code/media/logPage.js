// The script of the page "Log database". It receives { type: 'logDatabase', view } (src/logPage/logPageView.ts) and builds the DOM with
// createElement and textContent only. It sends which button was pressed: the question, the folder and the work are the host's.
(function () {
  'use strict';

  const vscode = acquireVsCodeApi();
  const root = document.getElementById('log-database');

  function element(tag, text, data) {
    const node = document.createElement(tag);
    node.textContent = text;
    Object.entries(data || {}).forEach(function (entry) { node.setAttribute('data-' + entry[0], entry[1]); });
    return node;
  }

  function box(tag, data, children) {
    const node = element(tag, '', data);
    children.forEach(function (child) { node.appendChild(child); });
    return node;
  }

  function button(label, id, message, enabled) {
    const node = element('button', label, { act: id });
    node.setAttribute('type', 'button');
    node.disabled = !enabled;
    node.addEventListener('click', function () {
      if (!node.disabled) {
        vscode.postMessage(message);
      }
    });
    return node;
  }

  function plain(label, type, enabled) {
    return button(label, type, { type: type }, enabled);
  }

  function card(title, view, children) {
    const place = view.place === '' ? [] : [element('p', view.place, { place: '' })];
    return box('section', { card: title }, [element('h2', title, {}), element('p', view.line, { line: '', level: view.level })].concat(place, children));
  }

  function pcCard(view, free) {
    const old = view.old === '' ? [] : [element('p', 'Old files that are still there: ' + view.old, { old: '' }), plain('Remove the old files…', 'discard', free)];
    return card('This PC', view, [box('div', { part: 'tools' }, [
      plain('Move…', 'move', free && view.readable), plain('Open folder', 'openFolder', view.readable), plain('Restore…', 'restore', free),
    ])].concat(old));
  }

  function hour(choice, enabled) {
    const node = button(choice.label, 'hours ' + choice.hours, { type: 'hours', hours: choice.hours }, enabled);
    node.setAttribute('aria-pressed', choice.chosen ? 'true' : 'false');
    node.setAttribute('data-option', String(choice.hours));
    return node;
  }

  function shareCard(view, free) {
    const may = free && !view.copying;
    const tools = [plain('Choose…', 'choose', may)].concat(view.on ? [plain(view.copy, 'copy', may), plain('Stop sharing', 'stopSharing', may)] : []);
    const schedule = view.on ? [box('div', { part: 'schedule' }, [element('span', 'Copy: ', {})].concat(view.hours.map(function (choice) { return hour(choice, free); }), [element('span', view.schedule, { hint: '' })]))] : [];
    return card('Shared folder (NAS)', view, [box('div', { part: 'tools' }, tools)].concat(schedule, [
      element('p', 'Each PC keeps its own part there. The files are not encrypted. They hold names of machines, folders and programs.', { hint: '' }),
    ]));
  }

  function action(row, free) {
    if (row.action === 'update') {
      const node = button('Update the daemon', 'update ' + row.key, { type: 'openMachines' }, true);
      node.setAttribute('aria-label', 'Update the daemon of ' + row.name);
      return [node];
    }
    if (row.action === 'renew') {
      const node = button('Give it a new id…', 'renew ' + row.key, { type: 'renew', key: row.key }, free);
      node.setAttribute('aria-label', 'Give ' + row.name + ' a new id');
      return [node];
    }
    return [];
  }

  function showRuns(row, label) {
    if (row.source === '') {
      return [];
    }
    const node = button(label, 'runs ' + row.source, { type: 'showRuns', id: row.source }, true);
    node.setAttribute('aria-label', row.name + ': ' + label);
    return [node];
  }

  function table(name, heads, rows) {
    const cells = heads.map(function (text) {
      const head = element('th', text, {});
      head.setAttribute('scope', 'col');
      return head;
    });
    return box('table', { 'machine-list': name }, [box('thead', {}, [box('tr', {}, cells)]), box('tbody', {}, rows)]);
  }

  function line(row, free) {
    return box('tr', { machine: row.key }, [
      element('td', row.name, { name: '' }), element('td', row.collected, { collected: '' }), element('td', row.runs, { runs: '' }),
      element('td', row.state, { works: '', level: row.level }), box('td', { actions: '' }, showRuns(row, 'Show runs').concat(action(row, free))),
    ]);
  }

  function otherPcs(others) {
    return others.length === 0 ? [] : [element('h2', 'Other PCs in the shared database', {}), table('pcs', ['PC', 'Machines', ''], others.map(function (pc) {
      return box('tr', { pc: '' }, [element('td', pc.name, { name: '' }), element('td', pc.line, { works: '', level: pc.level }), box('td', { actions: '' }, showRuns(pc, 'Show runs of ' + pc.sourceName))]);
    }))];
  }

  const notice = element('p', '', { notice: '', level: 'none' });
  notice.setAttribute('aria-live', 'polite');

  function focused() {
    const act = document.activeElement === null ? undefined : document.activeElement.dataset.act;
    return typeof act === 'string' ? act : '';
  }

  /** A render replaces every element, and the focus must stay where it was. */
  function restoreFocus(act) {
    const node = act === '' ? null : root.querySelector('[data-act="' + act + '"]');
    if (node !== null && !node.disabled) {
      node.focus({ preventScroll: true });
    }
  }

  function render(view) {
    const act = focused();
    notice.textContent = view.busy === '' ? view.notice : view.busy;
    notice.setAttribute('data-level', view.busy === '' ? view.noticeLevel : 'none');
    root.replaceChildren.apply(root, [
      element('h1', 'AI OS Care: Log database', {}), notice, box('div', { part: 'cards' }, [pcCard(view.pc, view.free), shareCard(view.share, view.free)]),
      element('p', 'Logs are collected and copied on Windows, while you use a window of VS Code.', { hint: '' }), plain(view.reading ? 'Reading…' : 'Read again', 'refresh', !view.reading),
      element('h2', 'Machines of this PC', {}), table('machines', ['Machine', 'Collected', 'Runs', 'State', ''], view.rows.map(function (row) { return line(row, view.free); })),
    ].concat(otherPcs(view.others)));
    restoreFocus(act);
  }

  window.addEventListener('message', function (event) {
    if (event.data !== null && typeof event.data === 'object' && event.data.type === 'logDatabase') {
      render(event.data.view);
    }
  });
  vscode.postMessage({ type: 'ready' });
})();
