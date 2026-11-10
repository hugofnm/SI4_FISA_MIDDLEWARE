using Polyveroo.FrontService;

var builder = WebApplication.CreateBuilder(args);

var root = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath,
    builder.Configuration["Front:Root"] ?? "front"));
builder.Services.AddSingleton(new FileServer(root));

var app = builder.Build();

app.Logger.LogInformation("Fichiers du front servis depuis {Root}", root);
app.Run(context => context.RequestServices.GetRequiredService<FileServer>().Serve(context));

app.Run();
