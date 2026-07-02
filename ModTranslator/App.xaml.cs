using System.Net.Http;
using System.Windows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModTranslator.BLL.Services.GenerateFilesForTranslation;
using ModTranslator.BLL.Services.TranslateFiles;
using ModTranslator.BLL.Services.ValidateFiles;
using ModTranslator.BO.Objects.Settings;

namespace ModTranslator
{
    public partial class App : Application
    {
        private ServiceProvider? _serviceProvider;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            IConfiguration configuration = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
                .Build();

            AppSettings appSettings = new();
            configuration.Bind(appSettings);

            _serviceProvider = new ServiceCollection()
                .AddSingleton(configuration)
                .AddSingleton(appSettings)
                .AddSingleton<IGenerateFileToTranslateService, GenerateFileToTranslateService>()
                .AddSingleton<ITranslateFilesService, TranslateFilesService>()
                .AddSingleton<IValidateFilesService, ValidateFilesService>()
                .AddSingleton<HttpClient>()
                .AddSingleton<MainWindow>()
                .BuildServiceProvider();

            MainWindow window = _serviceProvider.GetRequiredService<MainWindow>();
            window.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _serviceProvider?.Dispose();
            base.OnExit(e);
        }
    }
}
