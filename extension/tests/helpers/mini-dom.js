'use strict';

/*
 * A tiny zero-dependency DOM stand-in for Node's built-in test runner.
 * It implements only what src/content/selectors.js touches:
 *   querySelector(All), matches, closest, contains, attributes, style,
 *   visibility (getClientRects), innerText/textContent, classes, ids, SVG
 *   child queries, :disabled, and basic attribute selectors.
 * Real browser behaviour is covered separately by tests/browser/run.mjs.
 */

const VOID_TAGS = new Set(['BR', 'IMG', 'INPUT', 'HR', 'META', 'LINK', 'SOURCE', 'AREA', 'BASE', 'COL']);
const BLOCK_TAGS = new Set(['DIV', 'P', 'LI', 'SECTION', 'ARTICLE', 'HEADER', 'FOOTER', 'MAIN', 'UL', 'OL', 'FORM', 'BLOCKQUOTE', 'H1', 'H2', 'H3', 'H4', 'H5', 'H6']);

class MiniEvent {
  constructor(type, init) {
    this.type = type;
    this.bubbles = !!(init && init.bubbles);
    this.cancelable = !!(init && init.cancelable);
    this.defaultPrevented = false;
    this.target = null;
    this.currentTarget = null;
    this._stopped = false;
    this.timeStamp = Date.now();
  }
  preventDefault() { if (this.cancelable) this.defaultPrevented = true; }
  stopPropagation() { this._stopped = true; }
  stopImmediatePropagation() { this._stopped = true; }
}

class MiniText {
  constructor(doc, text) {
    this.nodeType = 3;
    this.nodeName = '#text';
    this.ownerDocument = doc;
    this.parentNode = null;
    this._text = String(text);
  }
  get textContent() { return this._text; }
  set textContent(value) { this._text = String(value); }
  get parentElement() { return this.parentNode && this.parentNode.nodeType === 1 ? this.parentNode : null; }
}

class MiniElement {
  constructor(doc, tag) {
    this.nodeType = 1;
    this.ownerDocument = doc;
    this.tagName = String(tag).toUpperCase();
    this.nodeName = this.tagName;
    this.parentNode = null;
    this.childNodes = [];
    this._attrs = new Map();
    this.style = {};
    this._rect = null;
    this._visible = true;
    this._innerText = undefined;
    this._value = undefined;
    this._listeners = new Map();
  }

  get parentElement() { return this.parentNode && this.parentNode.nodeType === 1 ? this.parentNode : null; }
  get children() { return this.childNodes.filter((n) => n.nodeType === 1); }
  get firstChild() { return this.childNodes.length ? this.childNodes[0] : null; }
  get lastChild() { return this.childNodes.length ? this.childNodes[this.childNodes.length - 1] : null; }
  get childElementCount() { return this.children.length; }

  get id() { return this.getAttribute('id') || ''; }
  set id(value) { this.setAttribute('id', value); }
  get className() { return this.getAttribute('class') || ''; }
  set className(value) { this.setAttribute('class', value); }

  get hidden() { return this.hasAttribute('hidden'); }
  set hidden(value) { if (value) this.setAttribute('hidden', ''); else this.removeAttribute('hidden'); }
  get disabled() { return this.hasAttribute('disabled'); }
  set disabled(value) { if (value) this.setAttribute('disabled', ''); else this.removeAttribute('disabled'); }
  get readOnly() { return this.hasAttribute('readonly'); }
  set readOnly(value) { if (value) this.setAttribute('readonly', ''); else this.removeAttribute('readonly'); }
  get isContentEditable() {
    if (this.hasAttribute('contenteditable')) {
      const v = String(this.getAttribute('contenteditable')).toLowerCase();
      return v === '' || v === 'true' || v === 'plaintext-only';
    }
    return this.parentElement ? this.parentElement.isContentEditable : false;
  }

  getAttribute(name) {
    const key = String(name).toLowerCase();
    return this._attrs.has(key) ? this._attrs.get(key) : null;
  }
  hasAttribute(name) { return this._attrs.has(String(name).toLowerCase()); }
  setAttribute(name, value) { this._attrs.set(String(name).toLowerCase(), String(value)); }
  removeAttribute(name) { this._attrs.delete(String(name).toLowerCase()); }

  appendChild(node) {
    if (node.parentNode) node.parentNode.removeChild(node);
    node.parentNode = this;
    this.childNodes.push(node);
    return node;
  }
  removeChild(node) {
    const index = this.childNodes.indexOf(node);
    if (index !== -1) { this.childNodes.splice(index, 1); node.parentNode = null; }
    return node;
  }
  contains(other) {
    let node = other;
    while (node) {
      if (node === this) return true;
      node = node.parentNode;
    }
    return false;
  }

  get value() {
    if (this._value !== undefined) return this._value;
    return this.getAttribute('value') || '';
  }
  set value(v) { this._value = String(v); }

  get textContent() {
    let out = '';
    for (const child of this.childNodes) out += child.textContent;
    return out;
  }
  set textContent(value) {
    this.childNodes = [];
    if (value !== '' && value != null) this.appendChild(new MiniText(this.ownerDocument, String(value)));
  }

  get innerText() {
    if (this.tagName === 'TEXTAREA' || this.tagName === 'INPUT') return this.value;
    if (this._innerText !== undefined) return this._innerText;
    if (!isRendered(this)) return '';
    return computeInnerText(this);
  }
  set innerText(value) {
    this._innerText = String(value);
    if (this.tagName !== 'TEXTAREA' && this.tagName !== 'INPUT') {
      this.childNodes = [];
      const lines = String(value).split('\n');
      for (let i = 0; i < lines.length; i += 1) {
        if (i > 0) this.appendChild(new MiniElement(this.ownerDocument, 'br'));
        if (lines[i]) this.appendChild(new MiniText(this.ownerDocument, lines[i]));
      }
    }
  }

  getClientRects() {
    if (!isRendered(this)) return [];
    return [this.getBoundingClientRect()];
  }
  getBoundingClientRect() {
    if (!isRendered(this)) return { top: 0, left: 0, right: 0, bottom: 0, width: 0, height: 0 };
    if (this._rect) return Object.assign({ top: 600, left: 100, right: 500, bottom: 640, width: 400, height: 40 }, this._rect);
    return { top: 600, left: 100, right: 500, bottom: 640, width: 400, height: 40 };
  }
  scrollIntoView() {}
  focus() {}
  blur() {}
  click() {}

  addEventListener(type, listener) {
    if (!this._listeners.has(type)) this._listeners.set(type, []);
    this._listeners.get(type).push(listener);
  }
  removeEventListener(type, listener) {
    const list = this._listeners.get(type);
    if (!list) return;
    const i = list.indexOf(listener);
    if (i !== -1) list.splice(i, 1);
  }

  matches(selector) { return matchesAny(this, selector); }
  closest(selector) {
    let node = this;
    while (node && node.nodeType === 1) {
      if (matchesAny(node, selector)) return node;
      node = node.parentElement;
    }
    return null;
  }
  querySelectorAll(selector) {
    const out = [];
    const parsed = parseSelectorList(selector);
    (function walk(el) {
      for (const child of el.childNodes) {
        if (child.nodeType !== 1) continue;
        if (matchesParsed(child, parsed)) out.push(child);
        walk(child);
      }
    })(this);
    return out;
  }
  querySelector(selector) {
    const list = this.querySelectorAll(selector);
    return list.length ? list[0] : null;
  }
}

function computeInnerText(el) {
  let out = '';
  for (const child of el.childNodes) {
    if (child.nodeType === 3) {
      out += child.textContent;
      continue;
    }
    if (child.nodeType !== 1) continue;
    if (child.tagName === 'BR') { out += '\n'; continue; }
    if (!isRendered(child)) continue;
    const block = BLOCK_TAGS.has(child.tagName);
    const text = computeInnerText(child);
    if (block && text && out && !out.endsWith('\n')) out += '\n';
    out += text;
    if (block && text) out += '\n';
  }
  return out;
}

function isRendered(el) {
  let node = el;
  while (node && node.nodeType === 1) {
    if (node.hidden || node._visible === false) return false;
    if (node.style) {
      if (node.style.display === 'none' || node.style.visibility === 'hidden' || node.style.visibility === 'collapse') return false;
      if (node.style.opacity === '0' || node.style.opacity === 0) return false;
    }
    node = node.parentElement;
  }
  return true;
}

class MiniDocument {
  constructor(options) {
    const opts = options || {};
    this.nodeType = 9;
    this.ownerDocument = null;
    this.url = opts.url || 'https://chat.deepseek.com/';
    this.title = opts.title || 'DeepSeek - Into the Unknown';
    this.documentElement = new MiniElement(this, 'html');
    this.head = new MiniElement(this, 'head');
    this.body = new MiniElement(this, 'body');
    this.documentElement.appendChild(this.head);
    this.documentElement.appendChild(this.body);
    const doc = this;
    this.defaultView = {
      innerHeight: opts.innerHeight || 900,
      innerWidth: 1440,
      location: { href: this.url, pathname: (() => { try { return new URL(this.url).pathname; } catch (_e) { return '/'; } })() },
      getComputedStyle(el) {
        return Object.assign({ display: 'block', visibility: 'visible', opacity: '1', pointerEvents: 'auto' }, el.style || {});
      },
      getSelection() { return null; },
      Event: MiniEvent,
      InputEvent: MiniEvent,
      KeyboardEvent: MiniEvent,
      MouseEvent: MiniEvent,
      DataTransfer: function DataTransfer() { this.data = {}; this.setData = (t, v) => { this.data[t] = String(v); }; },
      ClipboardEvent: MiniEvent,
      document: doc
    };
  }
  createElement(tag) { return new MiniElement(this, tag); }
  createTextNode(text) { return new MiniText(this, text); }
  querySelectorAll(selector) { return this.documentElement.querySelectorAll(selector); }
  querySelector(selector) { return this.documentElement.querySelector(selector); }
  getElementById(id) {
    return this.querySelectorAll('[id]').find((el) => el.id === id) || null;
  }
}

/* ---------------- selector engine ---------------- */

const selectorCache = new Map();

/* Split "a, b c" into [[['a']], [['b'],['c']]] while respecting [attr="x y"]. */
function splitSelectorList(selector) {
  const out = [];
  let current = '';
  let bracket = 0;
  let quote = '';
  for (let i = 0; i < selector.length; i += 1) {
    const ch = selector[i];
    if (quote) {
      current += ch;
      if (ch === quote) quote = '';
      continue;
    }
    if (ch === '"' || ch === "'") { quote = ch; current += ch; continue; }
    if (ch === '[') bracket += 1;
    if (ch === ']') bracket = Math.max(0, bracket - 1);
    if (ch === ',' && bracket === 0) {
      if (current.trim()) out.push(current.trim());
      current = '';
      continue;
    }
    current += ch;
  }
  if (current.trim()) out.push(current.trim());
  return out;
}

/* Split a complex selector into descendant compounds. */
function splitCompounds(complex) {
  const parts = [];
  let current = '';
  let bracket = 0;
  let quote = '';
  for (let i = 0; i < complex.length; i += 1) {
    const ch = complex[i];
    if (quote) {
      current += ch;
      if (ch === quote) quote = '';
      continue;
    }
    if (ch === '"' || ch === "'") { quote = ch; current += ch; continue; }
    if (ch === '[') bracket += 1;
    if (ch === ']') bracket = Math.max(0, bracket - 1);
    if (/\s/.test(ch) && bracket === 0) {
      if (current) { parts.push(current); current = ''; }
      continue;
    }
    current += ch;
  }
  if (current) parts.push(current);
  return parts;
}

function parseSelectorList(selector) {
  const key = String(selector);
  if (selectorCache.has(key)) return selectorCache.get(key);
  const parsed = splitSelectorList(key).map(splitCompounds);
  selectorCache.set(key, parsed);
  return parsed;
}

function matchCompound(el, compound) {
  let rest = compound;
  if (!rest) return false;

  const tagMatch = /^([a-zA-Z][\w-]*|\*)/.exec(rest);
  if (tagMatch) {
    if (tagMatch[1] !== '*' && el.tagName !== tagMatch[1].toUpperCase()) return false;
    rest = rest.slice(tagMatch[0].length);
  }

  while (rest.length) {
    const ch = rest[0];
    if (ch === '.') {
      const m = /^\.([\w-]+)/.exec(rest);
      if (!m) return false;
      const classes = String(el.className || '').split(/\s+/).filter(Boolean);
      if (classes.indexOf(m[1]) === -1) return false;
      rest = rest.slice(m[0].length);
    } else if (ch === '#') {
      const m = /^#([\w-]+)/.exec(rest);
      if (!m || el.id !== m[1]) return false;
      rest = rest.slice(m[0].length);
    } else if (ch === '[') {
      const end = rest.indexOf(']');
      if (end === -1) return false;
      const inner = rest.slice(1, end).trim();
      rest = rest.slice(end + 1);
      const am = /^([\w:-]+)\s*(?:([*^$]?=)\s*(?:"([^"]*)"|'([^']*)'|([^\s\]]+)))?\s*(i)?$/.exec(inner);
      if (!am) return false;
      const name = am[1];
      if (!el.hasAttribute(name)) return false;
      if (!am[2]) continue;
      let actual = el.getAttribute(name);
      let expected = am[3] != null ? am[3] : (am[4] != null ? am[4] : am[5]);
      if (am[6]) { actual = actual.toLowerCase(); expected = expected.toLowerCase(); }
      if (am[2] === '=' && actual !== expected) return false;
      if (am[2] === '*=' && actual.indexOf(expected) === -1) return false;
      if (am[2] === '^=' && actual.indexOf(expected) !== 0) return false;
      if (am[2] === '$=' && actual.slice(-expected.length) !== expected) return false;
    } else if (rest.indexOf(':disabled') === 0) {
      if (!(el.disabled === true || el.hasAttribute('disabled'))) return false;
      rest = rest.slice(':disabled'.length);
    } else {
      return false;
    }
  }
  return true;
}

function matchesComplex(el, compounds) {
  if (!compounds.length) return false;
  if (!matchCompound(el, compounds[compounds.length - 1])) return false;
  let index = compounds.length - 2;
  let ancestor = el.parentElement;
  while (index >= 0 && ancestor) {
    if (matchCompound(ancestor, compounds[index])) index -= 1;
    ancestor = ancestor.parentElement;
  }
  return index < 0;
}

function matchesParsed(el, parsed) {
  for (const compounds of parsed) {
    if (matchesComplex(el, compounds)) return true;
  }
  return false;
}

function matchesAny(el, selector) {
  return matchesParsed(el, parseSelectorList(selector));
}

/* ---------------- builder helpers ---------------- */

function el(doc, tag, attrs, children) {
  const node = new MiniElement(doc, tag);
  let a = attrs;
  let c = children;
  if (a == null) a = {};
  if (Array.isArray(a) || typeof a === 'string') { c = a; a = {}; }
  for (const key of Object.keys(a)) {
    const value = a[key];
    if (key === 'style') { node.style = Object.assign({}, value); continue; }
    if (key === 'rect') { node._rect = value; continue; }
    if (key === 'visible') { node._visible = !!value; continue; }
    if (key === 'value') { node._value = String(value); continue; }
    if (key === 'text') { node.textContent = String(value); continue; }
    if (value === true) { node.setAttribute(key, ''); continue; }
    if (value === false || value == null) continue;
    node.setAttribute(key, String(value));
  }
  if (c == null) return node;
  const list = Array.isArray(c) ? c : [c];
  for (const child of list) {
    if (child == null) continue;
    if (typeof child === 'string') node.appendChild(new MiniText(doc, child));
    else node.appendChild(child);
  }
  return node;
}

function svgIcon(doc, options) {
  const opts = options || {};
  const svg = el(doc, 'svg', { 'data-icon': opts.icon || null, class: opts.class || null, 'aria-hidden': 'true' });
  if (opts.shape === 'rect') {
    svg.appendChild(el(doc, 'rect', { x: '6', y: '6', width: '12', height: '12', rx: '2' }));
  } else if (opts.shape !== 'none') {
    svg.appendChild(el(doc, 'path', { d: 'M12 4l8 8h-5v8h-6v-8H4z' }));
  }
  return svg;
}

function createDocument(options) {
  return new MiniDocument(options || {});
}

module.exports = { createDocument, el, svgIcon, MiniElement, MiniDocument, MiniText, MiniEvent };
