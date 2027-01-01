// The Machines page's script. It receives { type: 'machines', view } (src/machinesPage/machinesView.ts) and builds the DOM with
// createElement and textContent only. It sends a machine's KEY: whether something may be installed there, and the question before it,
// are the host's.
(function () {
  'use strict';

  const vscode = acquireVsCodeApi();
  const root = document.getElementById('machines-page');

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

  function named(node, label) {
    node.setAttribute('aria-label', label);
    return node;
  }

  function choice(row) {
    const node = button(row.chosen ? '☑' : '☐', 'choose ' + row.key, { type: 'choose', key: row.key }, true);
    node.setAttribute('role', 'checkbox');
    node.setAttribute('aria-checked', row.chosen ? 'true' : 'false');
    return named(node, 'Choose ' + row.name);
  }

  function actions(row) {
    const install = row.install === '' ? [] : [named(button(row.install, 'install ' + row.key, { type: 'install', key: row.key }, true), row.install + ' ' + row.name)];
    const check = row.known ? [named(button('Check', 'check ' + row.key, { type: 'check', key: row.key }, row.check), 'Check ' + row.name)] : [];
    return install.concat(check);
  }

  function line(row) {
    const name = [element('span', row.name, { label: '' })].concat(row.note === '' ? [] : [element('p', row.note, { hint: '' })]);
    return box('tr', { machine: row.key }, [
      box('td', { choice: '' }, row.install === '' ? [] : [choice(row)]), box('td', { name: '' }, name), element('td', row.version, { version: '' }),
      element('td', row.works, { works: '', level: row.level }), element('td', row.updates, { updates: '' }), box('td', { actions: '' }, actions(row)),
    ]);
  }

  function table(view) {
    const heads = ['', 'Machine', 'Daemon', 'Works?', 'Updates itself', ''].map(function (text) {
      const head = element('th', text, {});
      head.setAttribute('scope', 'col');
      return head;
    });
    return box('table', { 'machine-list': '' }, [box('thead', {}, [box('tr', {}, heads)]), box('tbody', {}, view.rows.map(line))]);
  }

  const notice = box('div', { notice: '', level: 'none' }, []);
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
    notice.replaceChildren.apply(notice, view.notice.map(function (text) { return element('p', text, {}); }));
    notice.setAttribute('data-level', view.noticeLevel);
    const tools = box('div', { part: 'tools' }, [
      button('Check all', 'checkAll', { type: 'checkAll' }, true),
      button('Install or update all', 'installAll', { type: 'installAll' }, view.installAll),
      button('Install or update the chosen ones', 'installChosen', { type: 'installChosen' }, view.installChosen),
      button('Add another server…', 'add', { type: 'add' }, true),
    ]);
    root.replaceChildren(element('h1', 'AI OS Care: Machines', {}), element('p', 'The newest daemon known here is ' + view.newest + '.', { hint: '' }), notice, table(view), tools);
    restoreFocus(act);
  }

  window.addEventListener('message', function (event) {
    if (event.data !== null && typeof event.data === 'object' && event.data.type === 'machines') {
      render(event.data.view);
    }
  });
  vscode.postMessage({ type: 'ready' });
})();
