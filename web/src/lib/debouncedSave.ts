export function createDebouncedSave(delayMs = 400) {
  let timer: ReturnType<typeof setTimeout> | null = null;

  return {
    schedule(run: () => void) {
      if (timer) clearTimeout(timer);
      timer = setTimeout(() => {
        timer = null;
        run();
      }, delayMs);
    },
    flush(run: () => void) {
      if (timer) clearTimeout(timer);
      timer = null;
      run();
    },
    cancel() {
      if (timer) clearTimeout(timer);
      timer = null;
    },
  };
}
