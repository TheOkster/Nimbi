const storeAccounts = {
  epic: { activityLabel: "Sync Epic achievements", codeLabel: "Paste the authorization code from Epic" },
  gog: { activityLabel: "Sync GOG activity", codeLabel: "Paste the URL from your browser after signing in" },
  playstation: { activityLabel: "Sync PlayStation trophies", codeLabel: "Paste the NPSSO value or JSON from Sony" },
} as const;

export type AccountStore = keyof typeof storeAccounts;

export function getStoreAccount(provider?: { id: string; accountFlow: string | null }): AccountStore | undefined {
  if (provider?.accountFlow === "standard" && Object.hasOwn(storeAccounts, provider.id))
    return provider.id as AccountStore;
}

export function storeAccountActions(provider: AccountStore) {
  return storeAccounts[provider];
}
