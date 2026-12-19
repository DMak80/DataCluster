using DataCluster.AdminPanel.Api.Inspection;
using DataCluster.AdminPanel.Core;

namespace DataCluster.AdminPanel.UnitTests;

public class AlertsMapperTests
{
    [Fact]
    public void FiltersBySeverityAndKind()
    {
        var alerts = new List<Alert>
        {
            new("a:x", AlertSeverity.Critical, "a", "x", "m", null, 1, "h", AlertRemedy.WorkerAuto, "r"),
            new("b:y", AlertSeverity.Warning, "b", "y", "m", null, 2, "h", AlertRemedy.OperatorRunbook, "r"),
        };

        var filtered = AlertsMapper.ApplyFilters(alerts, AlertSeverity.Warning, "b");
        var dto = AlertsMapper.Map(filtered).Single();

        dto.Severity.Should().Be("warning");
        dto.Remedy.Should().Be("operator-runbook");
        dto.Id.Should().Be("b:y");
    }
}
