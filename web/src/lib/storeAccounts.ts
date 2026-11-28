const storeAccounts = {
  ubisoft: { activityLabel: "Sync Ubisoft achievements", codeLabel: "Paste a Ubisoft remember-me ticket" },
  ea: { activityLabel: "Sync EA achievements and playtime", codeLabel: "Paste the EA access token or complete callback URL" },
  epic: { activityLabel: "Sync Epic achievements", codeLabel: "Paste the authorization code from Epic" },
  gog: { activityLabel: "Sync GOG activity", codeLabel: "Paste the URL from your browser after signing in" },
  playstation: { activityLabel: "Sync PlayStation trophies", codeLabel: "Paste the NPSSO value or JSON from Sony" },
  xbox: { activityLabel: "Sync Xbox playtime", codeLabel: "Paste the Microsoft sign-in code or callback URL" },
  amazon: { activityLabel: "Sync Amazon Games", codeLabel: "Amazon sign-in uses the macOS window" },
  battlenet: { activityLabel: "Sync Battle.net", codeLabel: "Battle.net sign-in uses the macOS window" },
  humble: { activityLabel: "Sync Humble DRM-free releases", codeLabel: "Humble sign-in uses the macOS window" },
} as const;

export type AccountStore = keyof typeof storeAccounts;

export function getStoreAccount(provider?: { id: string; accountFlow: string | null }): AccountStore | undefined {
  if (provider?.accountFlow === "standard" && Object.hasOwn(storeAccounts, provider.id))
    return provider.id as AccountStore;
}

export function storeAccountActions(provider: AccountStore) {
  return storeAccounts[provider];
}
