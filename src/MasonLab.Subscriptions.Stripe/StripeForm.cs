using System.Globalization;

namespace MasonLab.Subscriptions.Stripe;

// Stripe's form-encoded request body, with its bracket notation for nested and list values.
internal sealed class StripeForm
{
    private readonly List<KeyValuePair<string, string>> _fields = [];

    public IReadOnlyList<KeyValuePair<string, string>> Fields => _fields;

    public StripeForm Add(string name, string? value)
    {
        if (value is not null)
        {
            _fields.Add(new(name, value));
        }

        return this;
    }

    public StripeForm Add(string name, long? value) => Add(name, value?.ToString(CultureInfo.InvariantCulture));

    public StripeForm Add(string name, bool value) => Add(name, value ? "true" : "false");

    public StripeForm Metadata(string prefix, IEnumerable<KeyValuePair<string, string>> values)
    {
        foreach (var pair in values)
        {
            Add($"{prefix}[{pair.Key}]", pair.Value);
        }

        return this;
    }

    public FormUrlEncodedContent ToContent() => new(_fields);
}
