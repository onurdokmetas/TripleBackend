using System.Net;
using MaxMind.Db;

namespace TripleBackend.Services;

/// <summary>
/// The two letters shown before a player's name: TR, DE, US.
///
/// Where they come from is the user's rule -- the phone's SIM first, and only for a device with
/// no SIM the address the request came from. There is no way for the player to set it by hand,
/// also by the user's choice. Google is no help here: the sign-in token carries no country, and
/// the language it used to carry was a language, not a place.
///
/// The SIM is preferred because it rarely lies: an address says where a phone is today, or where
/// its VPN is, while the SIM says which country's network the player signed up to.
/// </summary>
public static class Countries
{
    /// <summary>
    /// The code in capitals if it is one, null for anything else. Two ASCII letters is the whole
    /// test, apart from the handful of codes that exist in the lists but name no country: they
    /// are what an address database answers when it does not know, and "XX Onur" would read as
    /// a real place.
    /// </summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        string code = raw.Trim().ToUpperInvariant();
        if (code.Length != 2) return null;
        if (code[0] < 'A' || code[0] > 'Z' || code[1] < 'A' || code[1] > 'Z') return null;

        return NotCountries.Contains(code) ? null : code;
    }

    /// <summary>The SIM's code when it has one, otherwise the address's.</summary>
    public static string? Choose(string? sim, string? fromAddress) =>
        Normalize(sim) ?? Normalize(fromAddress);

    private static readonly HashSet<string> NotCountries =
        ["XX", "ZZ", "EU", "AP", "T1", "A1", "A2", "O1"];
}

/// <summary>
/// Which country an address belongs to, from DB-IP's free country database (CC BY 4.0 -- the
/// privacy policy names them, which the licence asks for).
///
/// A file on the server rather than a service: the answer is needed once per sign-in, and
/// sending every player's address to somebody else to ask would be the one thing here worth
/// writing into the privacy policy. Cloudflare would have handed the country over in a header,
/// but the domain is DNS-only, and moving every connection behind its proxy for two letters was
/// not a trade worth making.
///
/// No file, no answer: the server still starts, and a player with no SIM simply has no code.
/// </summary>
public interface IAddressCountry
{
    string? Lookup(IPAddress? address);
}

public sealed class AddressCountry : IAddressCountry, IDisposable
{
    private readonly Reader? reader;

    public AddressCountry(IConfiguration configuration, ILogger<AddressCountry> logger)
    {
        string? path = configuration["GeoIp:CountryDatabase"];

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            logger.LogWarning("No country database at {Path}; countries come from the SIM only", path);
            return;
        }

        reader = new Reader(path, FileAccessMode.MemoryMapped);
        logger.LogInformation("Country database {Path} built {Built}", path,
            reader.Metadata.BuildDate.ToString("yyyy-MM-dd"));
    }

    public string? Lookup(IPAddress? address)
    {
        if (reader is null || address is null) return null;

        // Nginx forwards the address as IPv4 mapped into IPv6 on some paths; the database keys
        // IPv4 addresses on their own.
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();

        try
        {
            var entry = reader.Find<Dictionary<string, object>>(address);
            return entry is not null && entry.TryGetValue("country", out var country)
                   && country is Dictionary<string, object> fields
                   && fields.TryGetValue("iso_code", out var iso)
                ? iso as string
                : null;
        }
        catch (Exception)
        {
            // A lookup that fails costs the player their two letters, nothing more.
            return null;
        }
    }

    public void Dispose() => reader?.Dispose();
}
