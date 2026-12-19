using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using GentleHealersApi.Services.Email;
using GentleHealersApi.Services;
using GentleHealersApi.Services.Interfaces;
using GentleHealersApi.DTOs;
using GentleHealersApi.DTOs.GoogleCalendar;
using GentleHealersApi.Services.GoogleCalendar;
using GentleHealersApi.Services.Appointment;
using GentleHealersApi.Services.Interfaces.Patient;
using GentleHealersApi.Services.Patient;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
GentleHealersApi.Extensions.TreatmentCodeServiceExtensions.AddTreatmentCodeImport(builder.Services);

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowVueClient", policy =>
    {
        policy.WithOrigins("http://localhost:5173", "http://localhost:4173")
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

var jwtSettings = builder.Configuration.GetSection("Jwt");
var key = Encoding.ASCII.GetBytes(jwtSettings["Key"]!);

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtSettings["Issuer"],
        ValidAudience = jwtSettings["Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(key)
    };
});
builder.Services.Configure<GoogleCalendarOptions>(
    builder.Configuration.GetSection(GoogleCalendarOptions.SectionName));

builder.Services.AddAuthorization();
builder.Services.AddDataProtection();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

builder.Services.AddProblemDetails();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddSingleton<ISqlConnectionFactory, SqlConnectionFactory>();
builder.Services.AddScoped<IPatientService, PatientService>();
builder.Services.AddScoped<IPatientProfileService, PatientProfileService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IPatientRegistrationService, PatientRegistrationService>();
builder.Services.AddScoped<IPatientPracticeImportService, PatientPracticeImportService>();
builder.Services.AddScoped<ISpecialtyService, SpecialtyService>();
builder.Services.AddScoped<IGeneralPractitionerPracticeService, GeneralPractitionerPracticeService>();
builder.Services.AddScoped<ITreatmentCodeService, TreatmentCodeService>();
builder.Services.AddScoped<IReferralService, ReferralService>();
builder.Services.AddScoped<ReferralBookingService>();
builder.Services.Configure<EmailSettings>(builder.Configuration.GetSection("Email"));
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddScoped<IRoleService, RoleService>();
builder.Services.AddHttpClient<IGoogleCalendarService, GoogleCalendarService>();
builder.Services.AddScoped<IAppointmentSchedulingService, AppointmentSchedulingService>();
builder.Services.AddScoped<IAppointmentService, AppointmentService>();
builder.Services.AddScoped<ILocationAdminService, LocationAdminService>();
builder.Services.AddScoped<IPatientMedicationService, PatientMedicationService>();
builder.Services.AddScoped<IPatientAllergyService, PatientAllergyService>();
builder.Services.AddScoped<IPatientRecordDocumentService, PatientRecordDocumentService>();
builder.Services.AddScoped<IPatientRecordItemService, PatientRecordItemService>();
builder.Services.AddScoped<IAccountActivationService, AccountActivationService>();
builder.Services.AddScoped<IPatientRecordAccessService, PatientRecordAccessService>();

var app = builder.Build();


// using (var scope = app.Services.CreateScope())
// {
//     try
//     {
//         string adminConnectionString = "Server=localhost,1433;Database=GentleHealers;User Id=SA;Password=StrongPassword123;TrustServerCertificate=True;";
        
//         var seeder = new DatabaseSeeder(adminConnectionString);
//         seeder.SeedDatabase();
        
//         Console.WriteLine("Database seeding is succesvol voltooid!");
//     }
//     catch (Exception ex)
//     {
//         Console.WriteLine($"Fout tijdens het seeden van de database: {ex.Message}");
//     }
// }

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (builder.Environment.IsEnvironment("Testing"))
{
    builder.Configuration.AddUserSecrets<Program>();

    // Safeguard: Ensure that the testing environment is using a database whose name starts with "Test"
    var connStr = builder.Configuration.GetConnectionString("DefaultConnection") ?? "";
    var dbName = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connStr).InitialCatalog;
    if (!dbName.StartsWith("Test", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException($"Testing-omgeving gebruikt database '{dbName}', verwacht een naam die met 'Test' begint.");
}
app.UseHttpsRedirection();

app.UseCors("AllowVueClient");

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
