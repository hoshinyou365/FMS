global using FMS.Controllers;
global using FMS;
global using FMS.Models;
using Microsoft.AspNetCore.Authentication.Cookies;//use to set up cookie authentication
using Microsoft.Extensions.FileSystemGlobbing.Internal.Patterns;//use to set up file system globbing patterns
using Microsoft.EntityFrameworkCore;//connect database, migration, and query data
using System.Security.Claims;//get the user claims from the cookie

var builder = WebApplication.CreateBuilder(args);//used to configure the application, add services, and build the app
builder.Services.AddControllersWithViews();
builder.Services.AddSqlServer<DB>($@"
    Data Source=(LocalDB)\MSSQLLocalDB;
    AttachDbFilename={builder.Environment.ContentRootPath}\FMS_DB.mdf;
    Database=FMS_DB;
    Trusted_Connection=True;
    TrustServerCertificate=True;
");
var app = builder.Build();

app.MapGet("/", () => "Hello World!");

app.Run();
