// The help page's script. It receives { type: 'help', view } (src/help/helpView.ts) with every article of one language, and
// { type: 'copied' } when the clipboard has what a button asked for. It builds
// the DOM with createElement and textContent only. The search, the links and Back work here; the host saves the language and copies.
(function () {
  'use strict';

  const vscode = globalThis.wslCareApi || (globalThis.wslCareApi = acquireVsCodeApi());
  const root = document.getElementById('help');
  let view;
  // VS Code ends a page that is hidden: what `keep` saved is its place when it is shown again.
  const place = Object.assign({ open: '', term: '', back: [] }, vscode.getState());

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

  function button(label, data, run) {
    const node = element('button', label, data);
    node.setAttribute('type', 'button');
    node.addEventListener('click', run);
    return node;
  }

  function articles() {
    return view.groups.flatMap(function (group) { return group.articles; });
  }

  function go(id) {
    place.back.push(place.open);
    show(id);
  }

  function keep() {
    vscode.setState(place);
  }

  function show(id) {
    place.open = id;
    keep();
    render();
    top();
  }

  /** A new place is read from its heading: the button that was pressed is gone. */
  function top() {
    heading.focus({ preventScroll: true });
    window.scrollTo(0, 0);
  }

  function say(text) {
    notice.textContent = text;
  }

  function title(text) {
    heading = element('h1', text);
    heading.setAttribute('tabindex', '-1');
    return heading;
  }

  // ---- The text. ----

  function span(one) {
    if (one.kind === 'article') {
      return button(one.text, { link: one.to }, function () { go(one.to); });
    }
    if (one.kind === 'page') {
      const link = element('a', one.text);
      link.setAttribute('href', one.to);
      return link;
    }
    return element({ bold: 'strong', code: 'code' }[one.kind] || 'span', one.text);
  }

  function block(one) {
    if (one.kind === 'list') {
      return filled(element('ul', ''), one.items.map(function (item) { return filled(element('li', ''), item.map(span)); }));
    }
    return one.kind === 'block' ? element('pre', one.text) : filled(element('p', ''), one.spans.map(span));
  }

  function part(title, children) {
    return filled(element('section', ''), [element('h2', title)].concat(children));
  }

  function picture(one) {
    const image = element('img', '');
    image.setAttribute('src', one.url);
    // The caption says what the picture shows, so a screen reader reads it one time.
    image.setAttribute('alt', '');
    return filled(element('figure', ''), [image, filled(element('figcaption', ''), one.caption.map(span))]);
  }

  function caseBox(one) {
    const words = view.words;
    return filled(element('div', '', { case: '' }), [[words.see, one.see], [words.cause, one.why], [words.act, one.act]].map(function (row) {
      return filled(element('div', '', { 'case-row': '' }), [element('strong', row[0]), filled(element('div', ''), row[1].map(block))]);
    }));
  }

  function copyButton(label, message) {
    return button(label, { copy: message.type }, function () {
      say('');
      vscode.postMessage(message);
    });
  }

  function article(one) {
    const copies = [copyButton(view.words.copy, { type: 'copy', id: one.id })]
      .concat(one.id === 'ask-ai' ? [copyButton(view.words.copyAll, { type: 'copyAll' })] : []);
    const parts = one.parts.map(function (p) { return part(p.title, p.blocks.map(block)); });
    const cases = one.cases.length === 0 ? [] : [part(view.words.cases, one.cases.map(caseBox))];
    // The pictures stand right after "What it is".
    return [filled(element('div', '', { part: 'actions' }), [backButton()].concat(copies)), title(one.title)]
      .concat(parts.slice(0, 1), one.pictures.map(picture), parts.slice(1), cases);
  }

  function backButton() {
    return button('← ' + view.words.contents, { back: '' }, function () { show(place.back.pop() || ''); });
  }

  // ---- The contents, and what the search finds. ----

  function contents(found) {
    const groups = view.groups.map(function (group) {
      const hits = group.articles.filter(function (one) { return found.includes(one.id); });
      return hits.length === 0 ? undefined : part(group.title, [filled(element('ul', '', { contents: '' }), hits.map(function (one) {
        return filled(element('li', ''), [button(one.title, { link: one.id }, function () { go(one.id); })]);
      }))]);
    }).filter(Boolean);
    say(groups.length === 0 ? view.words.nothing : '');
    return groups;
  }

  function hits() {
    const asked = place.term.toLowerCase().split(/\s+/).filter(Boolean);
    return articles().filter(function (one) { return asked.every(function (word) { return one.words.includes(word); }); }).map(function (one) { return one.id; });
  }

  // ---- The page. The search box stays while its results change, so the typing goes on. ----

  const search = element('input', '');
  search.setAttribute('type', 'search');
  search.value = place.term;
  const language = element('select', '');
  const body = element('div', '', { body: '' });
  let heading = body;
  // The one live region of the page. It stays when it has nothing to say.
  const notice = element('p', '', { notice: '' });
  notice.setAttribute('aria-live', 'polite');
  search.addEventListener('input', function () {
    place.term = search.value;
    place.open = '';
    keep();
    if (view) {
      render();
    }
  });
  language.addEventListener('change', function () { vscode.postMessage({ type: 'language', language: language.value }); });

  function head() {
    search.setAttribute('placeholder', view.words.search);
    search.setAttribute('aria-label', view.words.search);
    language.setAttribute('aria-label', view.words.language);
    language.replaceChildren(...view.languages.map(function (one) {
      const option = element('option', one.name);
      option.setAttribute('value', one.id);
      return option;
    }));
    language.value = view.languages.find(function (one) { return one.chosen; }).id;
    root.setAttribute('lang', language.value);
  }

  function render() {
    const one = articles().find(function (a) { return a.id === place.open; });
    say('');
    body.replaceChildren(...(one === undefined ? [title(view.words.help)].concat(contents(hits())) : article(one)));
  }

  window.addEventListener('message', function (event) {
    if (Object(event.data).type === 'help') {
      view = event.data.view;
      head();
      if (view.open) {
        show(view.open);
        vscode.postMessage({ type: 'opened' });
      } else {
        render();
      }
    } else if (Object(event.data).type === 'copied') {
      say(view.words.copied);
    }
  });

  root.replaceChildren(filled(element('div', '', { 'help-head': '' }), [search, language]), notice, body);
  vscode.postMessage({ type: 'ready' });
})();
