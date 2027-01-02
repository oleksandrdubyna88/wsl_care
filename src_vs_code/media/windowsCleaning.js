// The script of the page "Cleaning on Windows". It receives { type: 'windowsCleaning', view } (src/windowsCleaningPage/cleaningView.ts) and
// builds the DOM with createElement and textContent only. It sends which button was pressed: the questions, the reads and the work are the host's.
(function () {
  'use strict';

  const vscode = acquireVsCodeApi();
  const root = document.getElementById('windows-cleaning');
  /** The groups that the person opened. A render replaces every element, and they must stay open. */
  const opened = new Set();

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

  function button(label, id, press, enabled) {
    const node = element('button', label, { press: id });
    node.setAttribute('type', 'button');
    node.disabled = !enabled;
    node.addEventListener('click', function () {
      if (!node.disabled) {
        press();
      }
    });
    return node;
  }

  function sender(label, type, enabled) {
    return button(label, type, function () { vscode.postMessage({ type: type }); }, enabled);
  }

  function paragraph(line) {
    return element('p', line.text, { level: line.level });
  }

  function group(item, index) {
    const paths = box('ul', { paths: '' }, item.paths.map(function (path) { return element('li', path, {}); }).concat(item.more === '' ? [] : [element('li', item.more, { more: '' })]));
    const head = button('', 'group ' + index + ' ' + item.id.replace(/["\\\]]/g, '_'), function () { show(!opened.has(item.id)); }, true);
    function show(open) {
      opened[open ? 'add' : 'delete'](item.id);
      paths.hidden = !open;
      head.textContent = (open ? '▾ ' : '▸ ') + item.title;
      head.setAttribute('aria-expanded', open ? 'true' : 'false');
    }
    head.setAttribute('data-group', '');
    show(opened.has(item.id));
    return box('div', { card: 'group' }, [head, paths]);
  }

  function list(part) {
    return box('section', { list: '' }, [element('h2', part.title, {})].concat(part.groups.map(group), part.more === '' ? [] : [element('p', part.more, { hint: '' })]));
  }

  function command(part) {
    return part === undefined ? [] : [element('p', part.why, {}), element('p', part.text, { command: '' })];
  }

  /** The state of the task and of the look is the live part: a screen reader hears each new line. */
  const state = box('div', { part: 'state' }, []);
  state.setAttribute('aria-live', 'polite');
  /** What stands above and below it. Only their content is replaced: a live part that leaves the page and comes back is not read out. */
  const above = box('div', {}, []);
  const below = box('div', {}, []);
  root.replaceChildren(above, state, below);

  function focused() {
    const press = document.activeElement === null ? undefined : document.activeElement.dataset.press;
    return typeof press === 'string' ? press : '';
  }

  function restoreFocus(press) {
    const node = press === '' ? null : root.querySelector('[data-press="' + press + '"]');
    if (node !== null && !node.disabled) {
      node.focus({ preventScroll: true });
    }
  }

  function renderState(lines) {
    const text = JSON.stringify(lines);
    if (state.dataset.shown !== text) {
      state.setAttribute('data-shown', text);
      state.replaceChildren.apply(state, lines.map(paragraph));
    }
  }

  function render(view) {
    const press = focused();
    above.replaceChildren(
      element('h1', 'AI OS Care: Cleaning on Windows', {}),
      box('div', { part: 'actions' }, [sender('Read again', 'refresh', true), sender('Settings', 'settings', true), sender('Runs on Windows in Logs…', 'runs', true)]),
      element('h2', 'Old files in the Windows temp folder', {}), element('p', view.what, {}), paragraph(view.rule));
    renderState(view.lines);
    below.replaceChildren.apply(below, command(view.command).concat([box('div', { part: 'actions' }, view.buttons.map(function (one) { return sender(one.label, one.id, one.enabled); }))],
      view.folder === '' ? [] : [element('p', 'Looked in: ' + view.folder, { place: '' })], view.lists.map(list), view.stays === '' ? [] : [element('p', view.stays, { hint: '' })]));
    restoreFocus(press);
  }

  window.addEventListener('message', function (event) {
    if (event.data !== null && typeof event.data === 'object' && event.data.type === 'windowsCleaning') {
      render(event.data.view);
    }
  });
  vscode.postMessage({ type: 'ready' });
})();
