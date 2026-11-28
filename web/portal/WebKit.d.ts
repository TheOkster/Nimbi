interface Window {
  webkit?: {
    messageHandlers: {
      nimbiNintendoImport?: { postMessage(message: string | number): void };
      nimbiGogDiagnostic?: { postMessage(message: number): void };
      nimbiBattleNetImport?: { postMessage(message: string): void };
      nimbiHumbleImport?: { postMessage(message: string): void };
      nimbiUbisoftSignIn?: { postMessage(message: string): void };
    };
  };
}
