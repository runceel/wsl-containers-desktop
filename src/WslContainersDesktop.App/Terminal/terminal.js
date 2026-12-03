'use strict';
const term = new Terminal({
  cursorBlink: true, scrollback: 3000, screenReaderMode: true,
  minimumContrastRatio: 4.5, fontFamily: '"Cascadia Mono", Consolas, monospace',
  fontSize: 14, allowProposedApi: false, allowWindowOps: false
});
const fit = new FitAddon.FitAddon();
term.loadAddon(fit);
term.open(document.getElementById('terminal'));
// Output must never gain clipboard, navigation, title or notification privileges.
term.parser.registerOscHandler(52, () => true);
term.parser.registerOscHandler(8, () => true);
let session = 0;
let input = [];
let inputLength = 0;
let sending = false;
let stopped = false;
let resizing = false;
let desiredSize = null;
let lastSentSize = null;
const post = message => window.chrome.webview.postMessage(message);
function fail(message) {
  stopped = true;
  term.options.disableStdin = true;
  post({ kind: 'error', session, text: message });
}
function enqueue(text) {
  if (!session || stopped) return;
  if (inputLength + text.length > 262144) {
    fail('Terminal input queue is full. Reconnect before sending more input.');
    return;
  }
  // Keep UTF-16 surrogate pairs together across bridge messages.
  while (text.length) {
    let end = Math.min(8192, text.length);
    if (end < text.length && /[\uD800-\uDBFF]/.test(text[end - 1])) end--;
    const part = text.slice(0, end);
    text = text.slice(end);
    input.push(part);
    inputLength += part.length;
  }
  sendInput();
}
function sendInput() {
  if (sending || !input.length || stopped) return;
  sending = true;
  post({ kind: 'input', session, text: input[0] });
}
term.onData(enqueue);
term.attachCustomKeyEventHandler(event => {
  if (event.key === 'Escape' && event.ctrlKey && event.shiftKey) {
    if (event.type === 'keydown') post({ kind: 'escape', session });
    return false;
  }
  if (event.ctrlKey && event.shiftKey && ['c', 'v'].includes(event.key.toLowerCase())) {
    if (event.type === 'keydown') {
      if (event.key.toLowerCase() === 'c') post({ kind: 'copy', session, text: term.getSelection().slice(0, 262144) });
      else post({ kind: 'paste', session });
    }
    return false;
  }
  return true;
});
// Never let Chromium paste unreviewed content or open a context menu.
document.addEventListener('paste', event => {
  event.preventDefault();
  event.stopImmediatePropagation();
  post({ kind: 'paste', session });
}, true);
document.addEventListener('drop', event => { event.preventDefault(); event.stopImmediatePropagation(); }, true);
document.addEventListener('contextmenu', event => event.preventDefault());
function resize(force = false) {
  if (!session || document.hidden) return;
  const size = fit.proposeDimensions();
  if (!size) return;
  const cols = Math.max(2, Math.min(500, size.cols));
  const rows = Math.max(1, Math.min(300, size.rows));
  if (!force && lastSentSize?.cols === cols && lastSentSize?.rows === rows && !desiredSize) return;
  desiredSize = { cols, rows };
  sendResize();
}
function sendResize() {
  if (resizing || !desiredSize) return;
  const size = desiredSize;
  desiredSize = null;
  resizing = true;
  term.resize(size.cols, size.rows);
  lastSentSize = size;
  post({ kind: 'resize', session, ...size });
}
new ResizeObserver(() => resize()).observe(document.getElementById('terminal'));
document.addEventListener('visibilitychange', () => resize());
function theme() {
  const style = getComputedStyle(document.getElementById('terminal'));
  term.options.theme = { background: style.backgroundColor, foreground: style.color, cursor: style.color };
}
matchMedia('(forced-colors: active)').addEventListener('change', theme);
matchMedia('(prefers-color-scheme: dark)').addEventListener('change', theme);
window.chrome.webview.addEventListener('message', event => {
  const message = event.data;
  if (message.kind === 'output') {
    if (session !== message.session) {
      session = message.session;
      input = []; inputLength = 0; sending = false; resizing = false;
      desiredSize = null; lastSentSize = null; stopped = false;
      term.reset();
      term.options.disableStdin = false;
      resize(true);
    }
    term.write(message.text, () => post({ kind: 'parsed', session, sequence: message.sequence }));
  } else if (message.kind === 'inputAck' && message.session === session) {
    inputLength -= input.shift()?.length || 0;
    sending = false;
    sendInput();
  } else if (message.kind === 'resizeAck' && message.session === session) {
    resizing = false;
    sendResize();
  } else if (message.kind === 'paste' && message.session === session) {
    term.paste(message.text);
  } else if (message.kind === 'theme') {
    document.documentElement.style.colorScheme = message.text;
    theme();
    resize();
  } else if (message.kind === 'focus') {
    resize(); term.focus();
  }
});
theme();
post({ kind: 'ready' });
