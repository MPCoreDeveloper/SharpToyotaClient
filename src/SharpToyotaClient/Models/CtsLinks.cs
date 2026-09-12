namespace SharpToyotaClient.Models
{
    public record CtsLinks(
        string? Name,
        string? Link,
        object? ImageUrl,
        object? Body,
        object? ButtonText
    );
}