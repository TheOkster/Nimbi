import { createDebouncedSave } from "./debouncedSave";

type PersistedValue<T> = {
  load: () => T;
  save: (value: T) => void;
  flush: () => void;
};

export function createLocalStoragePersistence<T>(
  key: string,
  loadDefault: () => T,
  serialize: (value: T) => string,
  deserialize: (raw: string) => T | null,
  debounceMs = 250,
): PersistedValue<T> {
  const debounced = createDebouncedSave(debounceMs);
  let pending: T | null = null;

  return {
    load() {
      try {
        const raw = localStorage.getItem(key);
        if (!raw) return loadDefault();
        return deserialize(raw) ?? loadDefault();
      } catch {
        return loadDefault();
      }
    },
    save(value) {
      pending = value;
      debounced.schedule(() => {
        if (pending === null) return;
        localStorage.setItem(key, serialize(pending));
        pending = null;
      });
    },
    flush() {
      debounced.flush(() => {
        if (pending === null) return;
        localStorage.setItem(key, serialize(pending));
        pending = null;
      });
    },
  };
}
