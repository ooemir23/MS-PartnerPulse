using PartnerPulse.Helpers;
using System.Text.Json.Serialization;

namespace PartnerPulse.Models;

[JsonSerializable(typeof(PartnerCredentials))]
[JsonSerializable(typeof(DashboardSnapshot))]
[JsonSerializable(typeof(MetricBaseline))]
public partial class PartnerPulseJsonContext : JsonSerializerContext
{
}
