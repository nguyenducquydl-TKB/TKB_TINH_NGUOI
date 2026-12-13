using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Tkb.Security;
namespace Tkb.Web.Security;
public static class JobRegistration
{
    public static IServiceCollection AddSearchServices(this IServiceCollection services,IConfiguration config)
    {
        services.AddScoped<TenantResources>();services.AddScoped<DataPipeline>();services.AddScoped<CommandService>();
        services.AddScoped<PlanWorkflow>();services.AddScoped<SchoolConfigurations>();services.AddScoped<CommandSearch>();services.AddScoped<JobWorker>();services.AddHttpClient<WishAi>();services.AddScoped<IWishInterpreter>(s=>s.GetRequiredService<WishAi>());
        return services;
    }
    public static void AddWorkerStorage(this IServiceCollection services,IConfiguration config)
    {
        var plan=new ContestOptions();if(config.GetSection("Contest:Features").Exists())plan.Features=[];config.GetSection("Contest").Bind(plan);
        if(plan.Plan!="CONTEST_FREE"||plan.Features.Any(f=>!Enum.TryParse<Feature>(f,false,out var parsed)||!Enum.IsDefined(parsed))||config.GetValue<bool>("Workflow:DemoData")||config.GetValue<bool>("Demo:Enabled"))throw new InvalidOperationException("Worker requires production-isolated contest configuration.");
        services.AddSingleton(plan);services.AddDbContextFactory<SecurityDb>(o=>SchoolDatabase.Configure(o,config));
        var simple=new SimpleAccessOptions();config.GetSection("SimpleAccess").Bind(simple);services.AddSingleton(simple);
        services.AddScoped<AccessService>();services.AddSearchServices(config);
        services.AddDataProtection().SetApplicationName("TKB.TinhNguoi.Auth.v1").PersistKeysToFileSystem(new DirectoryInfo(config["Auth:KeyPath"]??throw new InvalidOperationException("Configure shared private keyring.")));
        services.AddHostedService<SearchBackgroundService>();
    }
}
