using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using LearnMarathi;
using LearnMarathi.Data;
using LearnMarathi.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<IMarathiCharacterRepository, MarathiCharacterRepository>();
builder.Services.AddScoped<IBasicWordRepository, BasicWordRepository>();
builder.Services.AddScoped<IPhraseRepository, PhraseRepository>();
builder.Services.AddScoped<INumberRepository, NumberRepository>();
builder.Services.AddScoped<IVerbRepository, VerbRepository>();
builder.Services.AddScoped<IVerbTenseRepository, VerbTenseRepository>();
builder.Services.AddScoped<IWordFormsService, WordFormsService>();
builder.Services.AddScoped<ISentenceRepository, SentenceRepository>();
builder.Services.AddScoped<ICommuteRepository, CommuteRepository>();
builder.Services.AddScoped<IStoryRepository, StoryRepository>();
builder.Services.AddScoped<ILineRepository, LineRepository>();
builder.Services.AddScoped<ISrsService, SrsService>();
builder.Services.AddScoped<IGlossaryService, GlossaryService>();
builder.Services.AddScoped<IPrefsService, PrefsService>();
builder.Services.AddScoped<IHardWordsService, HardWordsService>();
builder.Services.AddScoped<IStreakService, StreakService>();
builder.Services.AddScoped<IReviewService, ReviewService>();
builder.Services.AddScoped<IGoalService, GoalService>();
builder.Services.AddScoped<IBadgeService, BadgeService>();
builder.Services.AddScoped<IComprehensionService, ComprehensionService>();
builder.Services.AddScoped<ISentenceService, SentenceService>();
builder.Services.AddScoped<IAskService, AskService>();
builder.Services.AddScoped<IRolePlayService, RolePlayService>();
builder.Services.AddScoped<CommutePlayer>();

var host = builder.Build();
await SpokenMigration.RunAsync(host.Services.GetRequiredService<Microsoft.JSInterop.IJSRuntime>());
await host.RunAsync();
