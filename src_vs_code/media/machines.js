// The list of machines and the name of the chosen one, in the side panel and on the Logs page, and the tabs of the Logs page. It
// receives { type: 'machines', view } (src/servers/switchView.ts) and builds the DOM with createElement and textContent only. It
// sends a machine's KEY, a tab's name, or that the Logs page must open; whether a machine has that key is the host's question.
//
// A choice changes only the mark of the row and the words of the chosen machine: no row, button or line comes or goes.
(function () {
  'use strict';

  // A page loads several scripts in one document, and VS Code gives its API one time: the first script keeps it for the next.
  const vscode = globalThis.wslCareApi || (globalThis.wslCareApi = acquireVsCodeApi());
  // The view on the page, as text. The host posts on every change of anything; an equal view is not drawn again.
  let shown = '';
  const SIGNS = { neutral: '•', ok: '✓', warning: '⚠', critical: '✕' };

  function element(tag, text, data) {
    const node = document.createElement(tag);
    node.textContent = text;
    Object.entries(data).forEach(function (entry) { node.setAttribute('data-' + entry[0], entry[1]); });
    return node;
  }

  function filled(node, children) {
    children.forEach(function (child) { node.appendChild(child); });
    return node;
  }

  function button(label, data, message) {
    const node = element('button', label, data);
    node.setAttribute('type', 'button');
    node.addEventListener('click', function () { vscode.postMessage(message); });
    return node;
  }

  /** A text that is cut when it has no room, so its whole is in the title. */
  function cutText(node, text) {
    node.textContent = text;
    node.setAttribute('title', text);
  }

  // ---- The list. A row stays in the page while its machine is listed, and keeps its focus. ----

  const list = element('div', '', { part: 'machines' });
  const rows = new Map();

  /** The kit's status mark: a sign and a word beside the colour. */
  function markOf(mark) {
    const node = element('span', '', {});
    node.className = 'kit-mark kit-mark--' + mark.tone;
    const [sign, word] = [element('span', SIGNS[mark.tone], {}), element('span', mark.word, {})];
    [sign.className, word.className] = ['kit-mark__glyph', 'kit-mark__word'];
    sign.setAttribute('aria-hidden', 'true');
    return filled(node, [sign, word]);
  }

  function rowOf(machine) {
    const row = rows.get(machine.key) || button('', { machine: machine.key }, { type: 'machine', key: machine.key });
    rows.set(machine.key, row);
    const title = element('strong', '', {});
    cutText(title, machine.name);
    row.replaceChildren(title, element('span', machine.kind, { kind: '' }), ...(machine.mark ? [markOf(machine.mark)] : []));
    row.setAttribute('aria-pressed', machine.selected ? 'true' : 'false');
    return row;
  }

  // The keys in the list, and the chosen one. Rows are placed again only when the list changes, so it keeps its scroll position.
  let listed = '';
  let chosen = '';

  /** The row that has the focus: to place a row again takes the focus from it. */
  function place(nodes) {
    const held = document.hasFocus() ? nodes.filter(function (node) { return node === document.activeElement; }) : [];
    list.replaceChildren(...nodes);
    held.forEach(function (node) { node.focus({ preventScroll: true }); });
  }

  function renderList(machines) {
    const nodes = machines.map(rowOf);
    const keys = machines.map(function (machine) { return machine.key; });
    if (keys.join('\n') !== listed) {
      listed = keys.join('\n');
      Array.from(rows.keys()).filter(function (key) { return !keys.includes(key); }).forEach(function (key) { rows.delete(key); });
      place(nodes);
    }
    const at = machines.findIndex(function (machine) { return machine.selected; });
    if (at >= 0 && keys[at] !== chosen) {
      chosen = keys[at];
      nodes[at].scrollIntoView({ block: 'nearest' });
    }
  }

  // ---- The chosen machine: two lines that are always there. ----

  const name = element('strong', '', { 'machine-name': '' });
  const kind = element('span', '', { kind: '' });
  const openLogs = button('Open in Logs', { 'open-logs': '' }, { type: 'openLogs' });
  const line = element('p', '', { 'machine-line': '' });

  // ---- The tabs of the Logs page: the kit's, with the two halves of the page in them. ----

  const halves = { now: document.getElementById('panel'), history: document.getElementById('logs') };
  let tabs;
  let tabIds = '';
  // The tab that the host said last. The page shows a click at once, and an older word of the host does not take it back.
  let hostTab = '';

  function placeTabs(view) {
    tabIds = view.tabs.map(function (tab) { return tab.id; }).join(' ');
    tabs = globalThis.wslCareKit.createTabs(document, {
      idPrefix: 'logs', label: 'Now or history', selected: view.tab,
      tabs: view.tabs.map(function (tab) { return { id: tab.id, label: tab.label, content: halves[tab.id] }; }),
      onSelect: function (id) { vscode.postMessage({ type: 'tab', tab: id }); },
    });
    document.getElementById('tabs').replaceChildren(tabs.root);
  }

  function renderTabs(view) {
    if (view.tabs.map(function (tab) { return tab.id; }).join(' ') !== tabIds) {
      placeTabs(view);
    } else if (view.tab !== hostTab) {
      tabs.select(view.tab);
    }
    hostTab = view.tab;
  }

  function render(view) {
    renderList(view.machines);
    cutText(name, view.name);
    kind.textContent = view.kind;
    cutText(line, view.line);
    openLogs.hidden = view.tab !== '';
    renderTabs(view);
    shown = JSON.stringify(view);
  }

  function isObject(value) {
    return value !== null && typeof value === 'object';
  }

  /** One message of the host's: what changed at one time comes together (src/panel/joinedPosts.ts). */
  function postsIn(data) {
    return isObject(data) && data.type === 'together' && Array.isArray(data.posts) ? data.posts : [data];
  }

  window.addEventListener('message', function (event) {
    postsIn(event.data).filter(function (post) { return isObject(post) && post.type === 'machines'; }).forEach(function (post) {
      if (JSON.stringify(post.view) !== shown) {
        render(post.view);
      }
    });
  });

  openLogs.hidden = true;
  filled(document.getElementById('machines'), [element('h2', 'Machines', {}), list]);
  filled(document.getElementById('machine'), [filled(element('p', '', { part: 'chosen' }), [name, kind, openLogs]), line]);
})();
