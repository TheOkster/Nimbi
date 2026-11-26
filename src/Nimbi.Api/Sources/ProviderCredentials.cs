using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Nimbi.Api.Libraries;
using Nimbi.Api.Sources.Igdb;

namespace Nimbi.Api.Sources;

internal sealed record ProviderCredential(string? ClientId, string Secret);
internal sealed record ArtworkCredentialStatus(bool Configured, bool Saved, string? Error);
internal sealed class SteamGridDbOptions
{
    public string? ApiKey { get; set; }
}
internal sealed class ArtworkException(string message, int status = 502) : Exception(message)
{
    public int Status { get; } = status;
}

internal sealed class ProviderCredentials(
    NimbiDataPaths paths, IOptions<IgdbOptions> igdb, IOptions<SteamGridDbOptions> steamGridDb,
    ILogger<ProviderCredentials> logger)
{
    private readonly object _gate = new();
    private readonly NimbiKeychain _keychain = new(
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(paths.DataDirectory))));
    private Dictionary<string, ProviderCredential?>? _saved;

    public static bool SupportsArtwork(string provider) => provider is "igdb" or "steamgriddb";

    public ProviderCredential? Get(string provider)
    {
        lock (_gate)
        {
            var saved = LoadSaved();
            if (!saved.TryGetValue(provider, out var value) && OperatingSystem.IsMacOS())
            {
                value = _keychain.ReadLegacy(provider);
                if (value is not null) Save(provider, value);
            }
            return value ?? Fallback(provider);
        }
    }

    public ArtworkCredentialStatus Status(string provider)
    {
        lock (_gate)
        {
            try
            {
                var saved = _saved?.TryGetValue(provider, out var cached) == true ? cached is not null :
                    OperatingSystem.IsMacOS() && _keychain.HasCredential(provider);
                return new(saved || Fallback(provider) is not null, saved, null);
            }
            catch (ArtworkException error)
            {
                return new(false, false, error.Message);
            }
        }
    }

    public void Set(string provider, ProviderCredential? value)
    {
        lock (_gate)
        {
            LoadSaved();
            // Remove the old item before reporting a user-requested removal as successful.
            if (value is null && OperatingSystem.IsMacOS()) _keychain.DeleteLegacy(provider);
            Save(provider, value);
        }
    }

    private Dictionary<string, ProviderCredential?> LoadSaved() =>
        _saved ??= OperatingSystem.IsMacOS() ? _keychain.ReadCredentials() : new();

    private void Save(string provider, ProviderCredential? value)
    {
        var next = new Dictionary<string, ProviderCredential?>(_saved!) { [provider] = value };
        if (OperatingSystem.IsMacOS())
        {
            _keychain.WriteCredentials(next);
            if (value is not null)
            {
                try { _keychain.DeleteLegacy(provider); }
                catch (ArtworkException) { logger.LogWarning("The old {Provider} Keychain item could not be removed.", provider); }
            }
        }
        _saved = next;
    }

    private ProviderCredential? Fallback(string provider) => provider switch
    {
        "igdb" when igdb.Value.Configured => new(igdb.Value.ClientId!.Trim(), igdb.Value.ClientSecret!.Trim()),
        "steamgriddb" when !string.IsNullOrWhiteSpace(steamGridDb.Value.ApiKey) => new(null, steamGridDb.Value.ApiKey.Trim()),
        _ => null
    };
}

internal sealed class NimbiKeychain
{
    private static readonly byte[] Service = "Nimbi Credentials"u8.ToArray();
    private readonly byte[] _account;
    private readonly byte[]? _previousAccount;
    private readonly byte[] _legacyService;
    private const uint GenericPasswordClass = 0x67656e70; // 'genp'
    private const uint ServiceTag = 0x73766365; // 'svce'
    private const uint AccountTag = 0x61636374; // 'acct'
    private const uint LabelTag = 0x6c61626c; // 'labl'
    private const uint CommentTag = 0x69636d74; // 'icmt'

    public NimbiKeychain(string libraryId)
    {
        var team = OperatingSystem.IsMacOS() ? GetSigningTeam() : null;
        _account = Encoding.UTF8.GetBytes(team is null ? libraryId : $"{libraryId}:{team}");
        _previousAccount = team is null ? null : Encoding.UTF8.GetBytes(libraryId);
        _legacyService = Encoding.UTF8.GetBytes("Nimbi Artwork " + libraryId);
    }

    public Dictionary<string, ProviderCredential?> ReadCredentials()
    {
        var current = ReadItem<Dictionary<string, ProviderCredential?>>(Service, _account);
        if (current is not null) return current;
        if (_previousAccount is null) return new();
        var previous = ReadItem<Dictionary<string, ProviderCredential?>>(Service, _previousAccount);
        if (previous is null) return new();

        // Creating a new item binds its partition to the running signed app, rather than retaining the old build hash.
        WriteCredentials(previous);
        var migrated = ReadItem<Dictionary<string, ProviderCredential?>>(Service, _account) ?? throw Unreadable();
        var oldItem = FindItem(Service, _previousAccount);
        if (oldItem != IntPtr.Zero)
        {
            try { Delete(oldItem); }
            finally { Release(oldItem); }
        }
        return migrated;
    }

    public ProviderCredential? ReadLegacy(string provider) =>
        ReadItem<ProviderCredential>(_legacyService, Encoding.UTF8.GetBytes(provider));

    public void DeleteLegacy(string provider)
    {
        var item = FindItem(_legacyService, Encoding.UTF8.GetBytes(provider));
        if (item == IntPtr.Zero) return;
        try { Check(Delete(item)); }
        finally { Release(item); }
    }

    public bool HasCredential(string provider)
    {
        var item = FindItem(Service, _account);
        if (item == IntPtr.Zero && _previousAccount is not null)
            item = FindItem(Service, _previousAccount);
        if (item != IntPtr.Zero)
        {
            try
            {
                // Read the provider index without requesting the encrypted payload.
                var attribute = new KeychainAttribute[1] { new() { Tag = CommentTag } };
                var pin = GCHandle.Alloc(attribute, GCHandleType.Pinned);
                var attributes = new KeychainAttributeList(1, pin.AddrOfPinnedObject());
                try
                {
                    Check(CopyContent(item, IntPtr.Zero, ref attributes, IntPtr.Zero, IntPtr.Zero));
                    var comment = Marshal.PtrToStringUTF8(attribute[0].Data, checked((int)attribute[0].Length));
                    var index = JsonSerializer.Deserialize<Dictionary<string, bool>>(comment ?? "{}");
                    if (index?.TryGetValue(provider, out var present) == true) return present;
                }
                catch (JsonException) { throw Unreadable(); }
                finally
                {
                    FreeAttributes(ref attributes, IntPtr.Zero);
                    pin.Free();
                }
            }
            finally { Release(item); }
        }

        item = FindItem(_legacyService, Encoding.UTF8.GetBytes(provider));
        if (item == IntPtr.Zero) return false;
        Release(item);
        return true;
    }

    public void WriteCredentials(Dictionary<string, ProviderCredential?> credentials)
    {
        var item = FindItem(Service, _account);
        try
        {
            // Keep an empty signed entry so a legacy item that could not be removed is never loaded again.
            if (_previousAccount is null && credentials.Values.All(value => value is null))
            {
                if (item != IntPtr.Zero) Check(Delete(item));
                return;
            }

            var index = credentials.ToDictionary(entry => entry.Key, entry => entry.Value is not null);
            var comment = JsonSerializer.SerializeToUtf8Bytes(index);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(credentials);
            var commentPin = GCHandle.Alloc(comment, GCHandleType.Pinned);
            var servicePin = GCHandle.Alloc(Service, GCHandleType.Pinned);
            var accountPin = GCHandle.Alloc(_account, GCHandleType.Pinned);
            try
            {
                var commentAttribute = new KeychainAttribute
                    { Tag = CommentTag, Length = (uint)comment.Length, Data = commentPin.AddrOfPinnedObject() };
                KeychainAttribute[] values = item != IntPtr.Zero ? [commentAttribute] :
                [
                    new() { Tag = ServiceTag, Length = (uint)Service.Length, Data = servicePin.AddrOfPinnedObject() },
                    new() { Tag = LabelTag, Length = (uint)Service.Length, Data = servicePin.AddrOfPinnedObject() },
                    new() { Tag = AccountTag, Length = (uint)_account.Length, Data = accountPin.AddrOfPinnedObject() },
                    commentAttribute
                ];
                var valuesPin = GCHandle.Alloc(values, GCHandleType.Pinned);
                try
                {
                    var attributes = new KeychainAttributeList((uint)values.Length, valuesPin.AddrOfPinnedObject());
                    var status = item == IntPtr.Zero
                        ? Create(GenericPasswordClass, ref attributes, (uint)bytes.Length, bytes, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero)
                        : Modify(item, ref attributes, (uint)bytes.Length, bytes);
                    Check(status);
                }
                finally { valuesPin.Free(); }
            }
            finally
            {
                accountPin.Free();
                servicePin.Free();
                commentPin.Free();
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        finally { if (item != IntPtr.Zero) Release(item); }
    }

    private static IntPtr FindItem(byte[] service, byte[] account)
    {
        var status = Find(IntPtr.Zero, (uint)service.Length, service, (uint)account.Length, account,
            IntPtr.Zero, IntPtr.Zero, out var item);
        if (status == NotFound) return IntPtr.Zero;
        Check(status);
        return item;
    }

    private static string? GetSigningTeam()
    {
        if (CopySelf(0, out var code) != 0) return null;
        try
        {
            if (CopyStaticCode(code, 0, out var staticCode) != 0) return null;
            try
            {
                if (CopySigningInformation(staticCode, 1 << 1, out var info) != 0) return null;
                try
                {
                    if (!NativeLibrary.TryLoad(Security, out var library)) return null;
                    try
                    {
                        var key = Marshal.ReadIntPtr(NativeLibrary.GetExport(library, "kSecCodeInfoTeamIdentifier"));
                        var value = DictionaryGetValue(info, key);
                        var buffer = new byte[32];
                        if (value == IntPtr.Zero || !StringGetCString(value, buffer, buffer.Length, 0x08000100))
                            return null;
                        var team = Encoding.UTF8.GetString(buffer, 0, Array.IndexOf(buffer, (byte)0));
                        return team.Length == 10 && team.All(char.IsAsciiLetterOrDigit) ? team : null;
                    }
                    finally { NativeLibrary.Free(library); }
                }
                finally { Release(info); }
            }
            finally { Release(staticCode); }
        }
        finally { Release(code); }
    }

    private static T? ReadItem<T>(byte[] service, byte[] account) where T : class
    {
        var status = Read(IntPtr.Zero, (uint)service.Length, service, (uint)account.Length, account,
            out var length, out var data, IntPtr.Zero);
        if (status == NotFound) return null;
        Check(status);
        try
        {
            var bytes = new byte[checked((int)length)];
            try
            {
                Marshal.Copy(data, bytes, 0, bytes.Length);
                return JsonSerializer.Deserialize<T>(bytes) ?? throw Unreadable();
            }
            catch (JsonException) { throw Unreadable(); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        finally { Free(IntPtr.Zero, data); }
    }

    private static ArtworkException Unreadable() => new("Nimbi could not read the saved Keychain credentials.", 503);

    private static void Check(int status)
    {
        if (status != 0)
            throw new ArtworkException("Nimbi could not access the macOS Keychain. Unlock your login keychain and try again.", 503);
    }

    private const int NotFound = -25300;
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [StructLayout(LayoutKind.Sequential)]
    private struct KeychainAttribute
    {
        public uint Tag;
        public uint Length;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeychainAttributeList(uint count, IntPtr attributes)
    {
        public uint Count = count;
        public IntPtr Attributes = attributes;
    }

    [DllImport(Security, EntryPoint = "SecKeychainFindGenericPassword")]
    private static extern int Read(IntPtr keychain, uint serviceLength, byte[] service, uint accountLength,
        byte[] account, out uint passwordLength, out IntPtr password, IntPtr item);

    [DllImport(Security, EntryPoint = "SecKeychainFindGenericPassword")]
    private static extern int Find(IntPtr keychain, uint serviceLength, byte[] service, uint accountLength,
        byte[] account, IntPtr passwordLength, IntPtr password, out IntPtr item);

    [DllImport(Security, EntryPoint = "SecKeychainItemCreateFromContent")]
    private static extern int Create(uint itemClass, ref KeychainAttributeList attributes, uint length,
        byte[] data, IntPtr keychain, IntPtr access, IntPtr item);

    [DllImport(Security, EntryPoint = "SecKeychainItemModifyAttributesAndData")]
    private static extern int Modify(IntPtr item, ref KeychainAttributeList attributes, uint length, byte[] data);

    [DllImport(Security, EntryPoint = "SecKeychainItemCopyContent")]
    private static extern int CopyContent(IntPtr item, IntPtr itemClass, ref KeychainAttributeList attributes,
        IntPtr length, IntPtr data);

    [DllImport(Security, EntryPoint = "SecKeychainItemFreeContent")]
    private static extern int FreeAttributes(ref KeychainAttributeList attributes, IntPtr data);

    [DllImport(Security, EntryPoint = "SecKeychainItemDelete")]
    private static extern int Delete(IntPtr item);

    [DllImport(Security, EntryPoint = "SecKeychainItemFreeContent")]
    private static extern int Free(IntPtr attributes, IntPtr data);

    [DllImport(Security, EntryPoint = "SecCodeCopySelf")]
    private static extern int CopySelf(uint flags, out IntPtr code);

    [DllImport(Security, EntryPoint = "SecCodeCopyStaticCode")]
    private static extern int CopyStaticCode(IntPtr code, uint flags, out IntPtr staticCode);

    [DllImport(Security, EntryPoint = "SecCodeCopySigningInformation")]
    private static extern int CopySigningInformation(IntPtr code, uint flags, out IntPtr info);

    [DllImport(CoreFoundation, EntryPoint = "CFDictionaryGetValue")]
    private static extern IntPtr DictionaryGetValue(IntPtr dictionary, IntPtr key);

    [DllImport(CoreFoundation, EntryPoint = "CFStringGetCString")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool StringGetCString(IntPtr value, byte[] buffer, nint capacity, uint encoding);

    [DllImport(CoreFoundation, EntryPoint = "CFRelease")]
    private static extern void Release(IntPtr value);
}
