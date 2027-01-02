import assert from 'node:assert/strict';
import { createContext, runInContext, Script, type Context } from 'node:vm';

/**
 * The harness that RUNS the panel's page script (`media/panel.js`) — `common/testing.md`: a page is a
 * program, so it is executed and the DOM it builds is asserted, never its source matched as text.
 *
 * <p><b>Ported, not depended on</b> (plan §15g M7: E5 does not depend on the kit), from dew_flow_vscode_kit's
 * `src/test/pageHarness.ts` (2026-10-03, itself from ConnectOtherAIs): the `node:vm` sandbox with an EXPLICIT allowlist
 * of globals — `document`, `window`, `acquireVsCodeApi`, nothing of this process (no `require`, `process`, `fetch`,
 * `setTimeout`) —, the 5 s deadline on the script AND on every event dispatched into it afterwards (through a
 * trampoline run in the page's context), `null` for a selector miss, selector shapes refused rather than guessed,
 * `posted[]` structured-cloned, events bubbling up the tree.</p>
 *
 * <p><b>Stricter than the kit's, and stricter than a browser, never more permissive.</b> This page builds its whole
 * DOM itself, so the harness models `createElement` / `appendChild` / `replaceChildren` — and every element the page
 * touches is a PROXY that throws on any member the harness does not model. In particular every HTML sink —
 * `innerHTML`, `outerHTML`, `insertAdjacentHTML`, `document.write` — throws, `style` throws, `setAttribute` takes only
 * `role`, `scope`, `title`, `type`, `colspan`, `aria-*` and `data-*` (never `on*`, `style`, `src`, `href`), and
 * `createElement` only the tags a text page needs (never `script`, `img`, `iframe`, `a`, `style`, `link`) — since E6.S4 an
 * `input` too, the Logs page's date picker, with a string `value` and `min` / `max` (never a form, `formaction` or `select`). A page that
 * reached for any of them fails here, by name, even where a browser would have obliged. `textContent` takes only a
 * string (a browser would print `undefined` — the blank row this panel must never show) and, as in a browser,
 * replaces the element's children.</p>
 *
 * <p><b>W0 of `todo/PLAN_disk_health_E18.md` widened it by exactly the kit's DOM port, and nothing more</b> (the kit's
 * `research/PLAN_kit_components_storybook.md` §4.3): `setAttribute` also takes `id` and `tabindex`; an element also listens
 * for `keydown` and `input`; an element has `focus()`, recorded as the document's `activeElement` (and as `Page.activeElement`);
 * a dispatched event carries its `key` and a `preventDefault()` whose call is recorded (`Page.key`, `Page.type`, the result's
 * `defaultPrevented`). `style`, `on*`, `href`, a `change` or `focus` listener and every other member stay refused.</p>
 *
 * <p>`scrollIntoView()` does nothing here: the list of machines brings the chosen row in sight.</p>
 *
 * <p>One page may be given more with `Wider`: the help shows pictures, links to web pages, has a list to choose from and keeps its
 * place with `getState` / `setState`. Every other page stays as narrow as before.</p>
 */

const TIMEOUT_MS = 5000;

/** What a page may create: a text page's elements, nothing that loads, runs or navigates. */
export const CREATABLE = new Set(['DIV', 'SECTION', 'HEADER', 'H1', 'H2', 'H3', 'P', 'SPAN', 'TABLE', 'THEAD', 'TBODY', 'TR', 'TH', 'TD', 'BUTTON', 'UL', 'LI', 'SMALL', 'STRONG', 'INPUT']);

/**
 * The attributes `setAttribute` takes; `data-*` and `aria-*` by prefix. `min` / `max`: the Logs page's date picker (E6.S4).
 * `id` and `tabindex` (W0 of `todo/PLAN_disk_health_E18.md`): the kit's tabs derive an element id for every tab and panel and
 * keep a roving tabindex — the kit's DOM port, `research/PLAN_kit_components_storybook.md` §4.3 in `dew_flow_vscode_kit`.
 */
const ATTRIBUTES = new Set(['role', 'scope', 'title', 'type', 'colspan', 'min', 'max', 'id', 'tabindex']);

/** Event kinds a page may listen for on an element. `keydown` (the kit's tablist) and `input` (its search box): W0, the same port. */
const ELEMENT_EVENTS = new Set(['click', 'keydown', 'input']);

type Handler = (event: unknown) => void;

/** What one page may use beyond the rest: the help page shows pictures, links to web pages and keeps its place while it is hidden. */
export interface Wider {
  readonly tags: readonly string[];
  readonly attributes: readonly string[];
  readonly events: readonly string[];
  /** What `getState` answers when the page starts. */
  readonly state?: unknown;
}

const NARROW: Wider = { tags: [], attributes: [], events: [] };

/** The selector shapes this shim reads: `[data-x]`, `[data-x="y"]`, optionally behind a tag name. */
function selectorOf(selector: string, what: string): { tag: string | undefined; key: string; value: string | undefined } {
  const found = /^(?:([a-z][a-z0-9]*))?\[data-([a-z][a-z0-9-]*)(?:="([^"]*)")?\]$/.exec(selector);
  assert.ok(found !== null, `${what}(${JSON.stringify(selector)}): this harness reads only [data-x] and [data-x="y"], optionally behind a tag name`);

  return { tag: found[1]?.toUpperCase(), key: camel(found[2] ?? ''), value: found[3] };
}

/** `data-remove-prompt` is `dataset.removePrompt`, as a browser spells it. */
export function camel(attribute: string): string {
  return attribute.replace(/-([a-z])/g, (_all, letter: string) => letter.toUpperCase());
}

/** A page's element, as the TEST sees it: the raw object, with everything readable. */
export class Element {
  readonly children: Element[] = [];
  parent: Element | undefined = undefined;
  /** This element's OWN text — `textContent` reads it together with its descendants'. */
  text = '';
  className = '';
  hidden = false;
  disabled = false;
  /** An INPUT's value (E6.S4, the date picker): a string, as a browser holds it. */
  value = '';
  readonly dataset: Record<string, string> = {};
  readonly attributes: Record<string, string> = {};
  readonly handlers: { kind: string; run: Handler }[] = [];

  constructor(readonly tagName: string) {}

  /** As a browser's `textContent`: this element's text and every descendant's, in document order. */
  get textContent(): string {
    return this.text + this.children.map((child) => child.textContent).join('');
  }

  /** Every element under this one, depth first. */
  descendants(): Element[] {
    return this.children.flatMap((child) => [child, ...child.descendants()]);
  }

  matches(selector: string): boolean {
    return this.fits(selectorOf(selector, 'matches'));
  }

  /** Every element under this one matching `selector` — the shape checked FIRST, so a refused shape is refused even
   * where nothing could have matched (found by its own test: an empty element answered `[]` for `.hidden`). */
  all(selector: string): Element[] {
    const wanted = selectorOf(selector, 'querySelectorAll');
    return this.descendants().filter((e) => e.fits(wanted));
  }

  private fits(wanted: { tag: string | undefined; key: string; value: string | undefined }): boolean {
    const held = this.dataset[wanted.key];

    return held !== undefined && (wanted.value === undefined || held === wanted.value) && (wanted.tag === undefined || this.tagName === wanted.tag);
  }

  /** The one element under this one matching `selector` — exactly one, or the test fails naming it. */
  one(selector: string): Element {
    const found = this.all(selector);
    assert.equal(found.length, 1, `expected one ${selector}, found ${found.length}`);
    return found[0] as Element;
  }
}

/** What the running page offers a test. */
export interface Page {
  /** Every message the page posted, copied into this realm. */
  readonly posted: readonly unknown[];
  /** A message from the host, delivered to every `window` message listener as `{ data }`, under the deadline. */
  message(data: unknown): void;
  /** A click on an element of the page — its listeners, then each ancestor's — under the deadline. */
  click(element: Element): void;
  /** A keydown on an element of the page — its listeners, then each ancestor's — under the deadline; the event as the page left it. */
  key(element: Element, key: string): DispatchedEvent;
  /** Types into an INPUT of the page: sets its value, then dispatches `input` the way a click bubbles. */
  type(element: Element, text: string): DispatchedEvent;
  /** The person moves the focus to an element, as with the Tab key. */
  focus(element: Element): void;
  /** Chooses in a SELECT of the page: sets its value, then dispatches `change`. */
  choose(element: Element, value: string): void;
  /** What the page last gave `setState`. */
  readonly saved: unknown;
  /** The element the page last gave focus to — `document.activeElement` — or undefined while none has. */
  readonly activeElement: Element | undefined;
  /** How many times the page itself gave focus without `preventScroll`: a browser then scrolls that element into view. */
  readonly focusScrolls: number;
  /** The person goes to the editor: the page keeps its `activeElement`, and `document.hasFocus()` is false. */
  leave(): void;
  /** The elements the test handed in by id. */
  readonly ids: Readonly<Record<string, Element>>;
}

/** An event the test dispatched into the page, as the page left it: its type, the key it carried, whether a listener called `preventDefault()`. */
export interface DispatchedEvent {
  readonly type: string;
  readonly key: string | undefined;
  readonly defaultPrevented: boolean;
}

const SLOT = '\u0000dispatch';
const TRAMPOLINE = new Script(`globalThis[${JSON.stringify(SLOT)}]()`);

function runBounded(context: Context, sandbox: Record<string, unknown>, run: () => void): void {
  Object.defineProperty(sandbox, SLOT, { value: run, configurable: true, enumerable: false, writable: false });
  try {
    TRAMPOLINE.runInContext(context, { timeout: TIMEOUT_MS });
  } finally {
    delete sandbox[SLOT];
  }
}

/** The one door between the raw elements and what the page holds: a proxy per element, refusing what is not modelled. */
class Membrane {
  private readonly toProxy = new Map<Element, object>();
  private readonly toElement = new WeakMap<object, Element>();
  /** The element the page last gave focus to (`focus()`): what `document.activeElement` answers, and `Page.activeElement`. */
  active: Element | undefined = undefined;
  /** The `focus()` calls of the page that a browser would answer with a scroll. */
  scrolls = 0;
  /** `document.hasFocus()`. */
  here = true;
  /** The page's <body>: what an element must be attached to before it can take focus. */
  body: Element | undefined = undefined;

  constructor(readonly wider: Wider) {}

  /** `element.focus()`: as in a browser, only an ATTACHED, focusable element (a button, an input, or one with a tabindex attribute) takes focus; anywhere else it is a no-op. */
  focus(element: Element): void {
    if (this.body !== undefined && attached(element, [this.body]) && isFocusable(element)) {
      this.active = element;
    }
  }

  /** As in a browser, an element that is taken out of the page loses the focus, also when it is placed again at once. */
  removed(element: Element): void {
    if (this.active !== undefined && [element, ...element.descendants()].includes(this.active)) {
      this.active = undefined;
    }
  }

  view(element: Element): object {
    const known = this.toProxy.get(element);
    if (known !== undefined) {
      return known;
    }
    const proxy = new Proxy({}, strictTraps(this.members(element), element.tagName));
    this.toProxy.set(element, proxy);
    this.toElement.set(proxy, element);

    return proxy;
  }

  /** The element behind a value the page handed back — only one this page holds. */
  element(value: unknown, what: string): Element {
    const element = typeof value === 'object' && value !== null ? this.toElement.get(value) : undefined;
    assert.ok(element !== undefined, `${what}: not an element of this page`);
    return element;
  }

  /** Everything a page may read or write on `element`, by name. */
  private members(element: Element): Members {
    return elementMembers(element, this);
  }
}

interface Member {
  readonly get?: () => unknown;
  readonly set?: (value: unknown) => void;
}

type Members = Readonly<Record<string, Member>>;

/** The proxy traps: a modelled member is served; anything else — read, write, `in`, delete — throws, naming it. */
function strictTraps(members: Members, owner: string): ProxyHandler<object> {
  const refuse = (key: string | symbol, how: string): never => {
    const name = String(key);
    const sink = ['innerHTML', 'outerHTML', 'insertAdjacentHTML', 'write', 'writeln'].includes(name) ? ' (an HTML sink)' : '';
    throw new Error(`strict DOM: ${how} ${owner}.${name}${sink} is not modelled`);
  };

  return {
    get: (_target, key) => (typeof key === 'string' && members[key]?.get !== undefined ? members[key].get() : refuse(key, 'reading')),
    set: (_target, key, value) => {
      const member = typeof key === 'string' ? members[key] : undefined;
      if (member?.set === undefined) {
        return refuse(key, 'writing');
      }
      member.set(value);
      return true;
    },
    has: (_target, key) => typeof key === 'string' && key in members,
    deleteProperty: (_target, key) => refuse(key, 'deleting'),
    defineProperty: (_target, key) => refuse(key, 'defining'),
  };
}

function stringOnly(value: unknown, what: string): string {
  assert.ok(typeof value === 'string', `${what} takes a string, got ${typeof value} — a browser would print it, the panel must not`);
  return value;
}

function booleanOnly(value: unknown, what: string): boolean {
  assert.ok(typeof value === 'boolean', `${what} takes a boolean, got ${typeof value}`);
  return value;
}

function setAttribute(element: Element, name: unknown, value: unknown, wider: Wider): void {
  const key = stringOnly(name, 'setAttribute(name)');
  const text = stringOnly(value, `setAttribute(${key})`);
  if (key.startsWith('data-')) {
    element.dataset[camel(key.slice(5))] = text;
    return;
  }
  assert.ok(ATTRIBUTES.has(key) || key.startsWith('aria-') || wider.attributes.includes(key), `strict DOM: setAttribute(${JSON.stringify(key)}) is not modelled — never on*, style, src or href`);
  element.attributes[key] = text;
}

/** Places `child` under `parent`, refusing a cycle (a browser throws HierarchyRequestError too). */
function adopt(parent: Element, child: Element): void {
  assert.ok(child !== parent && !child.descendants().includes(parent), 'appendChild: an element cannot be placed inside itself');
  if (child.parent !== undefined) {
    child.parent.children.splice(child.parent.children.indexOf(child), 1);
  }
  child.parent = parent;
  parent.children.push(child);
}

function datasetView(element: Element): object {
  return new Proxy(element.dataset, {
    set: (target, key, value) => {
      target[String(key)] = stringOnly(value, `dataset.${String(key)}`);
      return true;
    },
  });
}

function classListView(element: Element): object {
  const names = (): string[] => element.className.split(/\s+/).filter((n) => n.length > 0);
  const write = (list: readonly string[]): void => { element.className = list.join(' '); };

  return {
    add: (...added: string[]) => write([...new Set([...names(), ...added])]),
    remove: (...gone: string[]) => write(names().filter((n) => !gone.includes(n))),
    contains: (name: string) => names().includes(name),
  };
}

function textMember(element: Element): Member {
  return {
    get: () => element.textContent,
    set: (value) => {
      element.text = stringOnly(value, 'textContent');
      for (const child of element.children.splice(0)) {
        child.parent = undefined;
      }
    },
  };
}

function treeMembers(element: Element, membrane: Membrane): Members {
  const fn = (run: (...args: unknown[]) => unknown): Member => ({ get: () => run });

  return {
    appendChild: fn((child) => { adopt(element, membrane.element(child, 'appendChild')); return child; }),
    replaceChildren: fn((...children) => {
      const adopted = children.map((c) => membrane.element(c, 'replaceChildren'));
      for (const old of element.children.splice(0)) {
        old.parent = undefined;
        membrane.removed(old);
      }
      adopted.forEach((c) => adopt(element, c));
    }),
    children: { get: () => element.children.map((c) => membrane.view(c)) },
    querySelector: fn((selector) => { const hit = element.all(stringOnly(selector, 'querySelector'))[0]; return hit === undefined ? null : membrane.view(hit); }),
    querySelectorAll: fn((selector) => element.all(stringOnly(selector, 'querySelectorAll')).map((e) => membrane.view(e))),
  };
}

function elementMembers(element: Element, membrane: Membrane): Members {
  return {
    tagName: { get: () => element.tagName },
    textContent: textMember(element),
    className: { get: () => element.className, set: (v) => { element.className = stringOnly(v, 'className'); } },
    hidden: { get: () => element.hidden, set: (v) => { element.hidden = booleanOnly(v, 'hidden'); } },
    disabled: { get: () => element.disabled, set: (v) => { element.disabled = booleanOnly(v, 'disabled'); } },
    value: { get: () => element.value, set: (v) => { element.value = stringOnly(v, 'value'); } },
    dataset: { get: () => datasetView(element) },
    classList: { get: () => classListView(element) },
    scrollIntoView: { get: () => () => undefined },
    focus: { get: () => (options?: { readonly preventScroll?: boolean }) => { membrane.scrolls += options?.preventScroll === true ? 0 : 1; membrane.focus(element); } },
    setAttribute: { get: () => (name: unknown, value: unknown) => setAttribute(element, name, value, membrane.wider) },
    getAttribute: { get: () => (name: unknown) => element.attributes[stringOnly(name, 'getAttribute')] ?? null },
    addEventListener: {
      get: () => (kind: unknown, run: unknown) => {
        const name = stringOnly(kind, 'addEventListener(kind)');
        assert.ok(ELEMENT_EVENTS.has(name) || membrane.wider.events.includes(name), `strict DOM: listening for ${name} on an element is not modelled`);
        assert.ok(typeof run === 'function', 'addEventListener(run) takes a function');
        element.handlers.push({ kind: name, run: run as Handler });
      },
    },
    ...treeMembers(element, membrane),
  };
}

interface Listeners {
  readonly window: Handler[];
}

function documentView(membrane: Membrane, ids: Readonly<Record<string, Element>>, body: Element): object {
  const members: Members = {
    getElementById: { get: () => (id: unknown) => { const hit = ids[stringOnly(id, 'getElementById')]; return hit === undefined ? null : membrane.view(hit); } },
    createElement: {
      get: () => (tag: unknown) => {
        const name = stringOnly(tag, 'createElement').toUpperCase();
        assert.ok(CREATABLE.has(name) || membrane.wider.tags.includes(name), `strict DOM: createElement(${JSON.stringify(tag)}) is not modelled — a text page creates no ${name}`);
        return membrane.view(new Element(name));
      },
    },
    body: { get: () => membrane.view(body) },
    hasFocus: { get: () => () => membrane.here },
    activeElement: { get: () => (membrane.active === undefined ? null : membrane.view(membrane.active)) },
    querySelector: { get: () => (selector: unknown) => { const hit = body.all(stringOnly(selector, 'querySelector'))[0]; return hit === undefined ? null : membrane.view(hit); } },
  };

  return new Proxy({}, strictTraps(members, 'document'));
}

function windowView(listeners: Listeners, wider: Wider): object {
  const members: Members = {
    ...(wider === NARROW ? {} : { scrollTo: { get: () => () => undefined } }),
    addEventListener: {
      get: () => (kind: unknown, run: unknown) => {
        assert.equal(kind, 'message', `strict DOM: window listens for message only, not ${String(kind)}`);
        assert.ok(typeof run === 'function', 'addEventListener(run) takes a function');
        listeners.window.push(run as Handler);
      },
    },
  };

  return new Proxy({}, strictTraps(members, 'window'));
}

function vscodeApi(posted: unknown[], state: { now: unknown }, wider: Wider): () => object {
  let acquired = false;

  return () => {
    assert.ok(!acquired, 'acquireVsCodeApi can only be called once — VS Code throws on a second call');
    acquired = true;
    const keeps: Members = wider === NARROW ? {} : { getState: { get: () => () => state.now }, setState: { get: () => (value: unknown) => { state.now = structuredClone(value); } } };
    return new Proxy({}, strictTraps({ postMessage: { get: () => (message: unknown) => { posted.push(structuredClone(message)); } }, ...keeps }, 'vscode'));
  };
}

/**
 * Bubble an event: the element's own listeners of `type`, then each ancestor's. It is ONE event as far as `preventDefault()`
 * goes — a listener anywhere on the path that calls it marks the whole dispatch, as in a browser — and the result says what
 * the page left of it. `key` rides a keydown only.
 */
function bubble(element: Element, membrane: Membrane, type: string, key?: string): DispatchedEvent {
  let prevented = false;
  for (let at: Element | undefined = element; at !== undefined; at = at.parent) {
    const event = { type, target: membrane.view(element), currentTarget: membrane.view(at), ...(key === undefined ? {} : { key }), preventDefault: () => { prevented = true; } };
    at.handlers.filter((h) => h.kind === type).forEach((h) => h.run(event));
  }

  return { type, key, defaultPrevented: prevented };
}

/** What a browser lets take focus without help: a button, an input, or any element with a `tabindex` attribute — and, unless it is disabled or hidden (itself or under a hidden ancestor), which is how the kit hides a tab panel. */
function isFocusable(element: Element): boolean {
  const takesFocus = element.tagName === 'BUTTON' || element.tagName === 'INPUT' || element.attributes.tabindex !== undefined;

  return takesFocus && !element.disabled && !hiddenWithAncestors(element);
}

/** Whether the element, or anything above it, is `hidden`. */
function hiddenWithAncestors(element: Element): boolean {
  for (let at: Element | undefined = element; at !== undefined; at = at.parent) {
    if (at.hidden) {
      return true;
    }
  }

  return false;
}
function attached(element: Element, roots: readonly Element[]): boolean {
  let top = element;
  while (top.parent !== undefined) {
    top = top.parent;
  }

  return roots.includes(top);
}

/**
 * Run a page script. `ids` are what `document.getElementById` answers with (each placed under `document.body`); every
 * other element the page has, it created itself.
 */
export function runPageScript(script: string, ids: Readonly<Record<string, Element>> = {}, wider: Wider = NARROW): Page {
  const state = { now: wider.state };
  const posted: unknown[] = [];
  const listeners: Listeners = { window: [] };
  const membrane = new Membrane(wider);
  const body = new Element('BODY');
  membrane.body = body;
  Object.values(ids).forEach((element) => adopt(body, element));
  const sandbox: Record<string, unknown> = {
    document: documentView(membrane, ids, body),
    window: windowView(listeners, wider),
    acquireVsCodeApi: vscodeApi(posted, state, wider),
  };
  const context = createContext(sandbox);
  runInContext(script, context, { timeout: TIMEOUT_MS });

  /** An event aimed at an element of the running page, under the deadline; what the page left of it. */
  const deliver = (element: Element, type: string, key?: string): DispatchedEvent => {
    assert.ok(attached(element, [body]), `this ${element.tagName} received a ${type} but is not in the running page`);
    let left: DispatchedEvent = { type, key, defaultPrevented: false };
    runBounded(context, sandbox, () => { left = bubble(element, membrane, type, key); });

    return left;
  };

  return {
    posted,
    ids,
    message: (data) => runBounded(context, sandbox, () => listeners.window.forEach((run) => run({ data }))),
    click: (element) => { deliver(element, 'click'); },
    focus: (element) => { membrane.focus(element); },
    leave: () => { membrane.here = false; },
    key: (element, key) => deliver(element, 'keydown', key),
    type: (element, text) => {
      assert.ok(attached(element, [body]), `this ${element.tagName} received an input but is not in the running page`);
      assert.equal(element.tagName, 'INPUT', `only an input can be typed into, not a ${element.tagName}`);
      element.value = text;

      return deliver(element, 'input');
    },
    choose: (element, value) => {
      assert.equal(element.tagName, 'SELECT', `only a select can be chosen in, not a ${element.tagName}`);
      assert.ok(element.children.some(({ tagName, attributes }) => tagName === 'OPTION' && attributes.value === value), `the select has no option ${value}`);
      element.value = value;
      deliver(element, 'change');
    },
    get saved() {
      return state.now;
    },
    get focusScrolls() {
      return membrane.scrolls;
    },
    get activeElement() {
      return membrane.active;
    },
  };
}
