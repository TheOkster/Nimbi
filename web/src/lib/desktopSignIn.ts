import type { AccountStore } from "../api/client";

type DesktopBridge = External & {
  sendMessage?: (message: string) => void;
  receiveMessage?: (receive: (message: string) => void) => void;
};

type Provider = AccountStore | "nintendo";
type ImportResult = { added: number; updated: number };
export type NintendoImportResult = ImportResult & {
  linkedContent: number;
  inferredBaseAdded: number;
  borrowed: number;
  issues: { title: string; reason: string }[];
};
type Result<T> = { import?: T; error?: string; cancelled?: boolean };

let pending: { type: string; complete: (result: Result<NintendoImportResult>) => void } | undefined;
let listening = false;

function bridge(): DesktopBridge {
  return window.external as DesktopBridge;
}

export function hasDesktopSignIn() {
  const native = bridge();
  return Boolean(native?.sendMessage && native?.receiveMessage);
}

export function openIntegrationLogs() {
  bridge()?.sendMessage?.("integration-logs:open");
}

export function controlNintendoImport(action: "show" | "reload" | "cancel") {
  bridge()?.sendMessage?.(`nintendo-import:${action}`);
}

export function openDesktopSignInPage(provider: AccountStore | "playstation-token") {
  const native = bridge();
  if (!native?.sendMessage) return false;
  native.sendMessage(`sign-in:${provider}`);
  return true;
}

export function desktopSignIn(provider: AccountStore): Promise<Result<ImportResult>>;
export function desktopSignIn(provider: "nintendo"): Promise<Result<NintendoImportResult>>;
export function desktopSignIn(provider: Provider): Promise<Result<NintendoImportResult>> {
  return requestDesktopResult(`sign-in:${provider}-native`, `${provider}-sign-in`);
}

export function forgetNintendoSignIn(): Promise<{ error?: string }> {
  return requestDesktopResult("nintendo-session:forget", "nintendo-session-forgotten");
}

export function forgetBattleNetSignIn(): Promise<{ error?: string }> {
  return requestDesktopResult("battlenet-session:forget", "battlenet-session-forgotten");
}

export function forgetHumbleSignIn(): Promise<{ error?: string }> {
  return requestDesktopResult("humble-session:forget", "humble-session-forgotten");
}

function requestDesktopResult(request: string, type: string): Promise<Result<NintendoImportResult>> {
  const native = bridge();
  if (!native?.receiveMessage || !native.sendMessage)
    return Promise.resolve({ error: "Open the macOS app to sign in." });
  if (pending) return Promise.resolve({ error: "Another sign-in is already in progress." });
  if (!listening) {
    native.receiveMessage(message => {
      try {
        const result = JSON.parse(message);
        if (!pending || result?.type !== pending.type) return;
        const { complete } = pending;
        pending = undefined;
        complete(result);
      } catch { /* Other desktop features can send plain text. */ }
    });
    listening = true;
  }
  return new Promise((resolve, reject) => {
    pending = { type, complete: resolve };
    try {
      native.sendMessage?.(request);
    } catch (error) {
      pending = undefined;
      reject(error);
    }
  });
}
