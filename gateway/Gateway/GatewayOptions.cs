using Microsoft.Extensions.Options;

namespace Gateway;

public class GatewayOptions
{
    public const string Section = "Gateway";

    public string FrontUrl { get; set; } = "";
    public string CooUrl { get; set; } = "";
    public string Ps7Url { get; set; } = "";
}

public class GatewayOptionsValidator : IValidateOptions<GatewayOptions>
{
    public ValidateOptionsResult Validate(string? name, GatewayOptions options)
    {
        var errors = new List<string>();
        Check(errors, nameof(options.FrontUrl), options.FrontUrl);
        Check(errors, nameof(options.CooUrl), options.CooUrl);
        Check(errors, nameof(options.Ps7Url), options.Ps7Url);
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static void Check(List<string> errors, string key, string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            errors.Add($"{GatewayOptions.Section}:{key} doit être une adresse http(s) complète (valeur actuelle : \"{url}\").");
    }
}
