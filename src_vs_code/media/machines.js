// The machine switch of the side panel and of the Logs page. It receives { type: 'machines', view } (src/servers/switchView.ts)
// and builds the DOM with createElement and textContent only. It sends a machine's KEY, a tab's name, or that the Logs page
// must open; whether a machine has that key is the host's question.
(function () {
  'use strict';

  // A page loads several scripts in one document, and VS Code gives its API one time: the first script keeps it for the next.
  const vscode = globalThis.wslCareApi || (globalThis.wslCareApi = acquireVsCodeApi());
  const root = document.getElementById('machines');
  // The view on the page, as text. The host posts on every change of anything; an equal view is not drawn again.
  let shown = '';
  // The switch's buttons: the name in `dataset`, and the attribute.
  const HELD = { machine: 'machine', tab: 'tab', openLogs: 'open-logs' };

  function element(tag, text, data) {
    const node = document.createElement(tag);
    node.textContent = text;
    Object.entries(data).forEach(function (entry) { node.setAttribute('data-' + entry[0], entry[1]); });
    return node;
  }

  function button(label, data, pressed, message) {
    const node = element('button', label, data);
    node.setAttribute('type', 'button');
    if (typeof pressed === 'boolean') {
      node.setAttribute('aria-pressed', pressed ? 'true' : 'false');
    }
    node.addEventListener('click', function () { vscode.postMessage(message); });
    return node;
  }

  function row(part, children) {
    const box = element('div', '', { part: part });
    children.forEach(function (child) { box.appendChild(child); });
    return box;
  }

  function machineButton(machine) {
    return button(machine.label, { machine: machine.key, level: machine.level }, machine.selected, { type: 'machine', key: machine.key });
  }

  function chosen(view) {
    const line = element('p', '', { 'machine-line': '' });
    line.appendChild(element('strong', view.name, {}));
    line.appendChild(element('span', ' ' + view.line, { level: view.level }));
    return line;
  }

  function tabButton(tab) {
    return button(tab.label, { tab: tab.id }, tab.selected, { type: 'tab', tab: tab.id });
  }

  function render(view) {
    const last = view.tabs.length === 0 ? [button('Open in Logs', { 'open-logs': '' }, undefined, { type: 'openLogs' })] : view.tabs.map(tabButton);
    const held = focused();
    root.setAttribute('data-tab', view.tab);
    root.replaceChildren(row('machines', view.machines.map(machineButton)), chosen(view), row('tabs', last));
    const again = held === undefined ? undefined : buttonOf(held);
    if (again !== undefined) {
      again.focus({ preventScroll: true });
    }
    shown = JSON.stringify(view);
  }

  /** The switch's button that has the focus, as its name and value, or undefined. A render replaces the buttons, and the focus must stay; a page
   * that the person has left (the editor has the focus) must not take it back. */
  function focused() {
    const data = document.activeElement === null || !document.hasFocus() ? {} : document.activeElement.dataset;
    const key = Object.keys(HELD).find(function (name) { return typeof data[name] === 'string'; });
    return key === undefined ? undefined : { key: key, value: data[key] };
  }

  function buttonOf(held) {
    return Array.from(root.querySelectorAll('[data-' + HELD[held.key] + ']')).find(function (node) { return node.dataset[held.key] === held.value; });
  }

  function isObject(value) {
    return value !== null && typeof value === 'object';
  }

  window.addEventListener('message', function (event) {
    if (isObject(event.data) && event.data.type === 'machines' && JSON.stringify(event.data.view) !== shown) {
      render(event.data.view);
    }
  });
})();
