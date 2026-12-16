// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

/// The provider key, never its translated caption or archive location, identifies a source.
public readonly record struct CataloguePolicy(bool Registered, bool ShowInCoverage) {
    public static string Identity(string body, string provider) {
        if (new[] {body, provider}.Any(s => string.IsNullOrWhiteSpace(s) || s.Contains(':')))
            throw new ArgumentException("Expected a body and provider key.");
        return body + ":" + provider;
    }

    public CataloguePolicy Apply(string action, bool busy) => action switch {
        "register" => this with { Registered = true },
        "unregister" when !busy => this with { Registered = false },
        "unregister" => throw new InvalidOperationException("Catalogue in use."),
        "show" when Registered => this with { ShowInCoverage = true },
        "hide" when Registered => this with { ShowInCoverage = false },
        _ => throw new ArgumentException("Invalid catalogue action.")
    };
}
