using System.Collections.Generic;

namespace SharpToyotaClient.Models
{
    public record PersonalizedSettings(
        object? Name,
        object? Link,
        object? ImageUrl,
        object? Body,
        object? ButtonText
    );
}