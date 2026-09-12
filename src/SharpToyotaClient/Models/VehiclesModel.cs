using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace SharpToyotaClient.Models
{
    public class VehiclesModel
    {
        [JsonPropertyName("status")]
        public Status? Status { get; set; }
        [JsonPropertyName("payload")]
        public List<Vehicle>? Payload { get; set; }
    }
}