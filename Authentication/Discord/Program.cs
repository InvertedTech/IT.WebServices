using IT.WebServices.Authentication.Services.Discord.Helpers;
using IT.WebServices.Models;
using IT.WebServices.Helpers;
using IT.WebServices.Authentication.Services.Discord.Clients;
using IT.WebServices.Authentication.Services.Discord.Data;
using IT.WebServices.Authentication.Services.Discord.Models.LinkedRoles;
using IT.WebServices.Authentication.Services.Discord.Services;

namespace IT.WebServices.Authentication.Services.Discord
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            var linkedRolesSettings = builder.Configuration.GetSection(LinkedRolesSettings.SectionName).Get<LinkedRolesSettings>()
                ?? throw new InvalidOperationException($"Missing configuration section \"{LinkedRolesSettings.SectionName}\"");

            var missing = linkedRolesSettings.MissingValues().ToList();
            if (missing.Count > 0)
                throw new InvalidOperationException($"{LinkedRolesSettings.SectionName} settings not set: {string.Join(", ", missing)}");

            builder.Services.AddSingleton(linkedRolesSettings);
            builder.Services.AddSingleton(new TokenProtector(linkedRolesSettings));
            builder.Services.Configure<AppSettings>(builder.Configuration.GetSection("AppSettings"));
            builder.Services.AddSingleton<MySQLHelper>();
            builder.Services.AddSingleton<ILinkedRolesProvider, SqlLinkedRolesProvider>();
            builder.Services.AddAuthenticationClasses();
            builder.Services.AddHttpClient<LinkedRolesClient>();
            builder.Services.AddTransient<ILinkedRolesService, LinkedRolesService>();
            builder.Services.AddSingleton<LinkStateStore>();

            // Site sign-in: reads the main site's JWT cookie, so ONUserHelper knows the member.
            builder.Services.AddJwtAuthentication();
            builder.Services.AddControllers();

            var app = builder.Build();

            var registered = await app.Services.GetRequiredService<LinkedRolesClient>()
                .RegisterMetadata([LinkedRolesClient.TierField]);

            if (!registered.IsOk)
                app.Logger.LogError("Discord tier field not registered: {Status} {Error}", registered.Status, registered.Error);

            app.UseRouting();
            app.UseJwtApiAuthentication();
            app.MapControllers();

            app.Run();
        }
    }
}
