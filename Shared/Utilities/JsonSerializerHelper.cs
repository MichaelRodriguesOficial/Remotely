using System.Text.Json;

namespace Monitaris.Shared.Utilities;

public class JsonSerializerHelper
{
    public static JsonSerializerOptions CaseInsensitiveOptions { get; } = new JsonSerializerOptions() { PropertyNameCaseInsensitive = true };
}
