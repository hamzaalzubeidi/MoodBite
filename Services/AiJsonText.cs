using System.Text.Json;

namespace MoodBite.Services
{
    public static class AiJsonText
    {
        public static string Clean(string json)
        {
            json = json.Trim();
            if (json.StartsWith("```json")) json = json[7..];
            else if (json.StartsWith("```")) json = json[3..];
            if (json.EndsWith("```")) json = json[..^3];
            return json.Trim();
        }

        public static bool IsValidMealPlan(string planJson)
        {
            if (string.IsNullOrWhiteSpace(planJson))
            {
                return false;
            }

            try
            {
                using var doc = JsonDocument.Parse(planJson);
                var root = doc.RootElement;
                return root.ValueKind == JsonValueKind.Array ||
                       (root.ValueKind == JsonValueKind.Object &&
                        root.TryGetProperty("days", out var days) &&
                        days.ValueKind == JsonValueKind.Array);
            }
            catch (JsonException)
            {
                return false;
            }
        }
    }
}
