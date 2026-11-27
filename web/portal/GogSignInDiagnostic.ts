(() => {
  const post = (event: number) => {
    try {
      window.webkit?.messageHandlers.nimbiGogDiagnostic?.postMessage(event);
    } catch { /* Diagnostics must never interfere with sign-in. */ }
  };
  const control = (event: Event) => event.target instanceof Element
    && event.target.closest("button,input[type=submit],[role=button]");
  addEventListener("pointerdown", event => {
    const target = control(event);
    if (target) post(target.matches(":disabled,[aria-disabled=true]") ? 2 : 1);
  }, true);
  addEventListener("click", event => { if (control(event)) post(3); }, true);
  addEventListener("invalid", () => post(4), true);
  addEventListener("submit", () => post(5), true);
  addEventListener("error", () => post(12));
  addEventListener("unhandledrejection", () => post(13));
  const fetch = window.fetch, then = Promise.prototype.then;
  window.fetch = function(...args) {
    post(6);
    return Reflect.apply(then, Reflect.apply(fetch, this, args), [
      (response: Response) => { post(7); return response; },
      (error: unknown) => { post(8); throw error; },
    ]);
  };
  const { send } = XMLHttpRequest.prototype;
  XMLHttpRequest.prototype.send = function(...args) {
    post(9);
    this.addEventListener("loadend", () => post(this.status ? 10 : 11), { once: true });
    try { return Reflect.apply(send, this, args); }
    catch (error) { post(12); throw error; }
  };
  post(0);
})();
