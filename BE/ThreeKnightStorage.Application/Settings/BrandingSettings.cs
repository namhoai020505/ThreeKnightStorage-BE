using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Settings;

public sealed class BrandingSettings
{
    public const string SectionName = "BrandingSettings";

    public string BrandName { get; set; } = "Three Knight Storage";
    public string SupportTeamName { get; set; } = "Three Knight Storage Support Team";
    public string ApiTitle { get; set; } = InfrastructureConstants.DefaultApiTitle;
    public string ApiDescription { get; set; } = InfrastructureConstants.DefaultApiDescription;
    public string SwaggerEndpointName { get; set; } = InfrastructureConstants.DefaultApiVersionLabel;
    public string WebRootFolder { get; set; } = InfrastructureConstants.DefaultWebRootFolder;
    public string NotificationHubPath { get; set; } = InfrastructureConstants.NotificationHubPath;
}
