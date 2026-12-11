using Microsoft.Extensions.DependencyInjection;
using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Printing;
using PrintAndScan4Ukraine.Services;
using PrintAndScan4Ukraine.ViewModel;
using System;
using System.Net.Http;

namespace PrintAndScan4Ukraine
{
    /// <summary>
    /// Composition root. All services, view models and windows are created here
    /// and resolved from the container; nothing else calls <c>new ApiService()</c>
    /// or constructs windows directly.
    /// </summary>
    public static class AppServices
    {
        public static ServiceProvider Build()
        {
            var services = new ServiceCollection();

            // --- Infrastructure ---
            services.AddSingleton<IDeviceIdentityService, DeviceIdentityService>();

            services.AddSingleton<ISessionManager>(sp =>
            {
                var bootstrapClient = new HttpClient(new SocketsHttpHandler
                {
                    PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                    MaxConnectionsPerServer = 2
                })
                {
                    BaseAddress = new Uri(AppSettingsManager.ApiBaseUrl.TrimEnd('/') + "/"),
                    Timeout = TimeSpan.FromSeconds(30)
                };

                return new SessionManager(sp.GetRequiredService<IDeviceIdentityService>(), bootstrapClient);
            });

            // A single HttpClient for the whole application, with per-request
            // session-token refresh handled by AuthHandler.
            services.AddSingleton<IApiService>(sp => new ApiService(sp.GetRequiredService<ISessionManager>()));

            services.AddSingleton<IPackageDataProvider, APIPackageDataProvider>();
            services.AddSingleton<IMainDataProvider, APIMainDataProvider>();
            services.AddSingleton<IPrintDataProvider, PrintDataProvider>();

            // --- Cross-cutting services ---
            services.AddSingleton<IDialogService, WpfDialogService>();
            services.AddSingleton<IFileService, WpfFileService>();
            services.AddSingleton<IUpdateService, AutoUpdaterUpdateService>();
            services.AddSingleton<IClock>(SystemClock.Instance);
            services.AddSingleton<IUserContext, UserContext>();
            services.AddSingleton<IWindowService, WindowService>();
            services.AddSingleton<IPackageIdValidator, PackageIdValidator>();
            services.AddSingleton(StartupOptions.Detect());

            // --- View models ---
            services.AddSingleton<MainViewModel>();
            services.AddTransient<PackagesViewModel>();
            services.AddTransient<SearchViewModel>();
            services.AddTransient<PrintViewModel>();

            // --- Windows ---
            services.AddTransient<MainWindow>();
            services.AddTransient<ScanWindow>();
            services.AddTransient<PrintWindow>();
            services.AddTransient<MarkAsArrivedWindow>();
            services.AddTransient<MarkAsDeliveredWindow>();
            services.AddTransient<SearchSelectionWindow>();

            return services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true
            });
        }
    }
}
