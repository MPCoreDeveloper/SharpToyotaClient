using System.Text.Json.Serialization;

namespace SharpToyotaClient.Models
{
    public record Capability(
        string? Name,
        object? Description,
        bool Value,
        Translation? Translation,
        bool Display,
        object? DisplayName
    );
}