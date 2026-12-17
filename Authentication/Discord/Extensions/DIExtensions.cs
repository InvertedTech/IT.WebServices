using IT.WebServices.Authentication.Services.Discord.Clients;
using IT.WebServices.Authentication.Services.Discord.Controllers;
using IT.WebServices.Authentication.Services.Discord.Data;
using IT.WebServices.Authentication.Services.Discord.Helpers;
using IT.WebServices.Authentication.Services.Discord.Helpers.BulkJobs;
using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
using IT.WebServices.Authentication.Services.Discord.Services;
using IT.WebServices.Helpers;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Reflection;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class DiscordLinkedRolesDIExtensions
    {
        // Discord's app settings live in the settings service (Public.Discord.App, Owner.Discord.App) and are read live.
        // Only the token encryption key comes from config: Auth:Discord:TokenEncryptionKey.
        // Expects the host to provide MySQLHelper and IUserDataProvider (AddAuthenticationClasses),
        // ONUserHelper (AddJwtAuthentication), the settings service, and controllers.
        // A missing or invalid key switches the feature off with a warning; it never stops the host.
        public static IServiceCollection AddDiscordLinkedRolesClasses(this IServiceCollection services, IConfiguration configuration)
        {
            var auth = configuration.GetSection(DiscordAuthSettings.SectionName).Get<DiscordAuthSettings>() ?? new DiscordAuthSettings();

            TokenProtector? protector = null;
            var problems = new List<string>();
            try
            {
                protector = new TokenProtector(auth);
            }
            catch (InvalidOperationException ex)
            {
                problems.Add(ex.Message);
            }

            var state = new DiscordLinkedRolesState(protector != null, problems);
            services.AddSingleton(state);
            services.AddHostedService<DiscordLinkedRolesStartup>();

            // Read-only pieces don't need the key, so the gRPC services can always answer (NotConfigured at worst).
            services.TryAddSingleton<SettingsHelper>();
            services.AddSingleton<DiscordSettingsReader>();
            services.AddSingleton<ILinkedRolesProvider, SqlLinkedRolesProvider>();
            services.AddSingleton<DiscordBulkHelper>();

            if (protector == null)
            {
                // Its dependencies aren't registered, so keep the link endpoints out of routing entirely.
                services.AddMvcCore().ConfigureApplicationPartManager(m => m.FeatureProviders.Add(new HideController(typeof(LinkedRolesController))));
                return services;
            }

            services.AddSingleton(auth);
            services.AddSingleton(protector);
            services.AddSingleton<LinkStateStore>();
            services.AddHttpClient<LinkedRolesClient>();
            services.AddTransient<ILinkedRolesService, LinkedRolesService>();
            services.AddTransient<SyncAllTiers>();
            services.AddTransient<RetryFailed>();
            services.AddTransient<RefreshExpiringTokens>();

            return services;
        }

        // The link controller is mapped with the host's controllers.
        public static IEndpointRouteBuilder MapDiscordLinkedRolesService(this IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGrpcService<DiscordService>();
            endpoints.MapGrpcService<AdminDiscordService>();
            return endpoints;
        }

        private sealed class HideController : IApplicationFeatureProvider<ControllerFeature>
        {
            private readonly TypeInfo controller;

            public HideController(Type controller)
            {
                this.controller = controller.GetTypeInfo();
            }

            public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
            {
                feature.Controllers.Remove(controller);
            }
        }
    }
}
