namespace SharpToyotaClient.Models
{
    public record Message(
        string? ResponseCode,
        string? Description,
        string? DetailedDescription
    );
}