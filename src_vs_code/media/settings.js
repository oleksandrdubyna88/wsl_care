// The Settings page's script. It receives { type: 'settings', view } (src/settingsPage/settingsView.ts) and builds the DOM with
// createElement and textContent only. It sends a setting's KEY, the new value as text, and the generation of the view: whether the
// change may be made, and whether it is asked first, is the host's question.
(function () {
  'use strict';

  const vscode = acquireVsCodeApi();
  const root = document.getElementById('settings');
  let view;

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

  function button(label, data, enabled, run) {
    const node = element('button', label, data);
    node.setAttribute('type', 'button');
    node.disabled = !enabled;
    node.addEventListener('click', function () {
      if (!node.disabled) {
        run(node);
      }
    });
    return node;
  }

  function send(key, value) {
    vscode.postMessage({ type: 'set', key: key, value: value, generation: view.generation });
  }

  function labelled(node, row) {
    node.setAttribute('aria-label', row.label);
    return node;
  }

  function switchControl(row, control) {
    const node = button(control.on ? 'On' : 'Off', { control: row.key }, view.editable, function () { send(row.key, control.on ? 'false' : 'true'); });
    node.setAttribute('role', 'switch');
    node.setAttribute('aria-checked', control.on ? 'true' : 'false');
    return [labelled(node, row)];
  }

  /** What the person typed over a setting and did not apply, by the key of the setting. */
  let drafts = new Set();

  /** A typed value, sent with Enter or with *Apply*. The button shows only while the field holds something else than the setting. */
  function field(row, value, type) {
    const node = labelled(element('input', '', { control: row.key }), row);
    function commit() {
      if (!node.disabled && node.value !== value) {
        send(row.key, node.value);
      }
    }
    const apply = button('Apply', { apply: row.key }, view.editable, commit);
    apply.hidden = true;
    node.addEventListener('input', function () {
      apply.hidden = node.value === value;
      drafts[apply.hidden ? 'delete' : 'add'](row.key);
      foldersButton();
      wslcButtons();
    });
    node.setAttribute('type', type);
    node.value = value;
    node.disabled = !view.editable;
    node.addEventListener('keydown', function (event) {
      if (event.key === 'Enter') {
        commit();
      }
    });
    return { node: node, apply: apply };
  }

  function numberControl(row, control) {
    const input = field(row, control.value, 'number');
    input.node.setAttribute('min', control.min);
    input.node.setAttribute('max', control.max);
    return [input.node, element('span', ' ' + control.unit + ' (' + control.min + ' to ' + control.max + ') ', { hint: '' }), input.apply];
  }

  function choiceControl(row, control) {
    return control.options.map(function (option) {
      const node = button(option.value, { option: row.key + '=' + option.value }, view.editable && !option.on, function () { send(row.key, option.value); });
      node.setAttribute('aria-pressed', option.on ? 'true' : 'false');
      return node;
    });
  }

  function checksControl(row, control) {
    const apply = button('Apply', { apply: row.key }, view.editable, function () { send(row.key, Array.from(on).join(',')); });
    const on = new Set(control.options.filter(function (option) { return option.on; }).map(function (option) { return option.value; }));
    const boxes = control.options.map(function (option) {
      const node = button(option.value, { option: row.key + '=' + option.value }, view.editable, function () {
        const now = !on.delete(option.value);
        if (now) {
          on.add(option.value);
        }
        node.setAttribute('aria-pressed', now ? 'true' : 'false');
        apply.hidden = false;
      });
      node.setAttribute('aria-pressed', option.on ? 'true' : 'false');
      return node;
    });
    apply.hidden = true;
    return boxes.concat([apply]);
  }

  function listControl(row, control) {
    const input = field(row, control.value, 'text');
    return [input.node, input.apply];
  }

  function noControl(row, control) {
    return [element('span', control.value, { value: '' }), element('span', ' ' + control.why, { hint: '' })];
  }

  const CONTROLS = { switch: switchControl, number: numberControl, choice: choiceControl, checks: checksControl, list: listControl, none: noControl };

  function controls(row) {
    const made = CONTROLS[row.control.kind](row, row.control);
    return row.folder ? made.concat([button('Choose archive folder…', { folder: '' }, view.editable, function () { vscode.postMessage({ type: 'chooseArchiveFolder', generation: view.generation }); })]) : made;
  }

  function reset(row) {
    return button('Reset', { reset: row.key }, view.editable, function () { vscode.postMessage({ type: 'reset', key: row.key, generation: view.generation }); });
  }

  /** Where the value comes from, and the reset of a value of the person. */
  function origin(row) {
    return [element('span', row.source, { own: row.own ? 'yes' : 'no' })].concat(row.own ? [reset(row)] : []);
  }

  function name(row) {
    const notes = [[row.note, 'note'], [row.warning === '' ? '' : 'The daemon does not follow this value: ' + row.warning, 'warning']];
    const lines = notes.filter(function (note) { return note[0] !== ''; }).map(function (note) { return element('p', note[0], { [note[1]]: '' }); });
    return box('td', { name: '' }, [element('span', row.label, { label: '' })].concat(lines));
  }

  function line(row) {
    return box('tr', { row: row.key }, [name(row), box('td', { change: '' }, controls(row)), box('td', { source: '' }, origin(row))]);
  }

  function heading(part) {
    const node = element('h2', part.title, { part: part.id });
    node.setAttribute('tabindex', '-1');
    return node;
  }

  let wanted = '';

  function searchBox(rows) {
    const input = element('input', '', { search: '' });
    input.setAttribute('type', 'text');
    input.setAttribute('aria-label', 'Search the settings');
    input.value = wanted;
    function narrow() {
      wanted = input.value;
      const text = wanted.trim().toLowerCase();
      rows.forEach(function (row) { row.node.hidden = !row.key.toLowerCase().includes(text); });
    }
    input.addEventListener('input', narrow);
    narrow();
    return box('p', {}, [element('span', 'Search: ', { hint: '' }), input]);
  }

  /** The old build folders: the button that looks and cleans now, and what it does or said. Its parts are drawn anew alone. */
  let folders;

  /** The age that the button uses must be the one that the person sees, so a typed one is applied first. */
  function foldersButton() {
    const button = foldersPart('button');
    if (button !== null) {
      const typed = drafts.has(view.buildFolders.key);
      button.disabled = !view.buildFolders.button.enabled || typed;
      foldersPart('draft').hidden = !typed;
    }
  }

  function foldersPart(name) {
    return folders === undefined ? null : folders.querySelector('[data-folders-' + name + ']');
  }

  function startButton(block) {
    return button(block.button.label, { 'folders-button': '' }, false, function () { vscode.postMessage({ type: 'buildFolders', days: block.days, generation: view.generation }); });
  }

  function foldersParts(block) {
    const title = element('strong', block.title, { 'folders-title': '' });
    title.setAttribute('tabindex', '-1');
    const draft = element('p', 'Apply the new age first, or type the old one again.', { 'folders-draft': '' });
    draft.hidden = true;
    const lines = block.lines.map(function (line) { return element('p', line, { 'folders-line': block.level }); });
    return [title].concat(lines, block.button ? [startButton(block)] : [], [draft]);
  }

  /** Empty for a daemon that can not clean them. */
  function drawFolders() {
    const parts = view.buildFolders ? foldersParts(view.buildFolders) : [];
    folders.replaceChildren.apply(folders, parts);
    folders.hidden = parts.length === 0;
    foldersButton();
  }

  function foldersLine() {
    folders = element('td', '', { folders: '' });
    folders.setAttribute('colspan', '3');
    folders.setAttribute('aria-live', 'polite');
    drawFolders();
    return box('tr', {}, [folders]);
  }

  /** The buttons of WSL containers, by the setting below which each stands. Their parts are drawn anew alone too. */
  let wslc = new Map();

  function wslcPart(block, name) {
    return wslc.get(block.after).querySelector('[data-wslc-' + name + ']');
  }

  /** What the button uses must be what the person sees, so a typed value is applied first. The button that stops uses nothing. */
  function wslcButtons() {
    view.wslc.filter(function (block) { return block.button && wslc.has(block.after); }).forEach(function (block) {
      const typed = !block.button.stops && block.keys.some(function (key) { return drafts.has(key); });
      wslcPart(block, 'button').disabled = !block.button.enabled || typed;
      wslcPart(block, 'draft').hidden = !typed;
    });
  }

  function wslcButton(block) {
    const message = block.button.stops ? { type: 'wslcStop' } : { type: 'wslc', id: block.id, generation: view.generation };
    return button(block.button.label, { 'wslc-button': block.id }, false, function () { vscode.postMessage(message); });
  }

  function wslcParts(block) {
    const title = element('strong', block.title, { 'wslc-title': block.id });
    title.setAttribute('tabindex', '-1');
    const draft = element('p', 'Apply the new value first, or type the old one again.', { 'wslc-draft': '' });
    draft.hidden = true;
    return [title].concat(block.lines.map(function (line) { return element('p', line, { 'wslc-line': block.level }); }), block.button ? [wslcButton(block)] : [], [draft]);
  }

  function drawWslc() {
    wslc.forEach(function (cell) { cell.hidden = true; });
    view.wslc.filter(function (block) { return wslc.has(block.after); }).forEach(function (block) {
      const cell = wslc.get(block.after);
      cell.replaceChildren.apply(cell, wslcParts(block));
      cell.hidden = false;
    });
    wslcButtons();
  }

  function wslcLine(key) {
    const cell = element('td', '', { wslc: key });
    cell.setAttribute('colspan', '3');
    cell.setAttribute('aria-live', 'polite');
    wslc.set(key, cell);
    return box('tr', {}, [cell]);
  }

  /** The settings of a button stand above it: the old build folders after their last one, WSL containers where the host says. */
  function withButtons(rows) {
    const last = rows.map(function (row) { return row.key.startsWith('buildOutput.'); }).lastIndexOf(true);
    const places = new Set(view.wslcPlaces);
    return rows.flatMap(function (row, index) {
      return [row.node].concat(index === last ? [foldersLine()] : [], places.has(row.key) ? [wslcLine(row.key)] : []);
    });
  }

  function section(part) {
    const rows = part.rows.map(function (row) { return { key: row.key, node: line(row) }; });
    const table = box('table', { settings: part.id }, [box('tbody', {}, part.id === 'cleaning' ? withButtons(rows) : rows.map(function (row) { return row.node; }))]);
    return box('section', { section: part.id }, [heading(part)].concat(part.search ? [searchBox(rows)] : [], [table]));
  }

  function jump(part) {
    return button(part.title, { jump: part.id }, true, function () { root.querySelector('h2[data-part="' + part.id + '"]').focus(); });
  }

  /** *Only count* writes `true` to the setting, *Clean* writes `false`. */
  function timerButton(row, label, id, value) {
    const pressed = String(row.control.on) === value;
    const node = button(label, { timer: id }, view.editable && !pressed, function () { send(row.key, value); });
    node.setAttribute('aria-pressed', pressed ? 'true' : 'false');
    return node;
  }

  function timer(row) {
    const warning = row.warning === '' ? [] : [element('p', row.warning, { warning: '' })];
    return box('div', { 'timer-box': '', row: row.key }, [element('strong', 'The timer: '), timerButton(row, 'Only count', 'count', 'true'), timerButton(row, 'Clean', 'clean', 'false')]
      .concat(origin(row), [element('p', view.timerLine, { hint: '' })], warning));
  }

  const notice = element('p', '', { notice: '', level: 'none' });
  notice.setAttribute('aria-live', 'polite');

  function header() {
    notice.textContent = view.notice;
    notice.setAttribute('data-level', view.noticeLevel);
    const again = button('Read again', { refresh: '' }, view.refresh, function () { vscode.postMessage({ type: 'refresh' }); });
    const extension = button('Settings of the extension', { extension: '' }, true, function () { vscode.postMessage({ type: 'extensionSettings' }); });
    const database = button('Log database: folders and schedule…', { database: '' }, true, function () { vscode.postMessage({ type: 'logDatabase' }); });
    return box('header', {}, [element('h1', 'AI OS Care: Settings'), element('p', view.scope, { hint: '' }), box('div', { part: 'tools' }, [again, extension, database]), notice]
      .concat(view.stops.map(function (stop) { return element('p', stop, { stop: '' }); })));
  }

  const HELD = ['control', 'option', 'apply', 'reset', 'timer', 'refresh', 'jump', 'search', 'folder', 'extension', 'database', 'foldersButton', 'foldersTitle', 'wslcButton', 'wslcTitle'];

  function dashed(key) {
    return key.replace(/[A-Z]/g, function (letter) { return '-' + letter.toLowerCase(); });
  }

  /** The selector of what has the focus, or ''. A render replaces every element, and the focus must stay where it was. */
  function focused() {
    const data = document.activeElement === null ? {} : document.activeElement.dataset;
    const key = HELD.find(function (known) { return typeof data[known] === 'string'; });
    return key === undefined ? '' : '[data-' + dashed(key) + '="' + data[key] + '"]';
  }

  /** The setting whose control it is: a reset is gone after the reset, and a chosen option is greyed. */
  function settingOf(selector) {
    return selector.startsWith('[data-timer=') ? view.timer.key : (/^\[data-(?:control|option|apply|reset)="([^"=]+)/.exec(selector) || ['', ''])[1];
  }

  let last = { selector: '', setting: '' };

  function isFree(node) {
    return node !== null && !node.disabled && !node.hidden;
  }

  /** The first control of the setting that can hold the focus. */
  function firstOf(setting) {
    const row = setting === '' ? null : root.querySelector('[data-row="' + setting + '"]');
    const places = row === null ? [] : ['control', 'option', 'timer'].flatMap(function (kind) { return Array.from(row.querySelectorAll('[data-' + kind + ']')); });
    return places.find(isFree) || null;
  }

  function placeOfFocus() {
    const same = last.selector === '' ? null : root.querySelector(last.selector);
    return isFree(same) || !view.editable ? same : firstOf(last.setting);
  }

  /** While a change runs its control is greyed and holds no focus, so the last one that had it is remembered. */
  function restoreFocus() {
    const node = placeOfFocus();
    if (isFree(node)) {
      node.focus({ preventScroll: true });
    }
  }

  function render(next) {
    const selector = focused();
    last = selector === '' ? last : { selector: selector, setting: settingOf(selector) };
    view = next;
    drafts = new Set();
    folders = undefined;
    wslc = new Map();
    const body = box('div', { part: 'body' }, [box('div', { part: 'jumps' }, view.parts.map(jump)), box('div', { part: 'settings' }, view.parts.map(section))]);
    drawWslc();
    root.replaceChildren(header(), box('div', {}, view.timer === undefined ? [] : [timer(view.timer)]), body);
    restoreFocus();
    vscode.postMessage({ type: 'rendered', rows: view.parts.reduce(function (sum, part) { return sum + part.rows.length; }, 0) });
  }

  /** A new state of the old build folders: nothing else is drawn, so what the person types stays. */
  function renderFolders(next) {
    view = Object.assign({}, view, { buildFolders: next });
    if (folders !== undefined) {
      const held = focused().startsWith('[data-folders-');
      drawFolders();
      if (held) {
        showFolders();
      }
    }
  }

  /** The button, or the heading while it can not be pressed. */
  function showFolders() {
    const place = [foldersPart('button'), foldersPart('title')].find(isFree);
    if (place !== undefined) {
      place.focus();
    }
  }

  /** A new state of WSL containers: nothing else is drawn, so what the person types stays. */
  function renderWslc(blocks) {
    const held = /^\[data-wslc-(?:button|title)="([^"]+)/.exec(focused());
    view = Object.assign({}, view, { wslc: blocks });
    drawWslc();
    if (held !== null) {
      const place = ['button', 'title'].map(function (name) { return root.querySelector('[data-wslc-' + name + '="' + held[1] + '"]'); }).find(isFree);
      if (place !== undefined) {
        place.focus();
      }
    }
  }

  const MESSAGES = { wslc: function (data) { renderWslc(data.blocks); }, settings: function (data) { render(data.view); }, buildFolders: function (data) { renderFolders(data.view); }, showBuildFolders: showFolders };

  window.addEventListener('message', function (event) {
    const data = event.data;
    if (data !== null && typeof data === 'object' && Object.hasOwn(MESSAGES, data.type)) {
      MESSAGES[data.type](data);
    }
  });
  vscode.postMessage({ type: 'ready' });
})();
