using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ExcelDataReader;
using ExcelDataReader.Exceptions;
using GentleHealersApi.DTOs.Admin;

namespace GentleHealersApi.Services;

internal sealed class PatientPracticeImportFileReader
{
    private const int MaximumRows = 5_000;
    private static readonly string[] PracticeColumns =
        ["practiceName", "practiceEmail", "practiceAddress", "practicePostalCode", "practiceCity", "practicePhone"];
    private static readonly string[] PatientColumns =
        ["firstName", "lastName", "dateOfBirth", "bsn", "email", "phone", "address", "postalCode", "city", "insurer", "policyNumber"];
    private static readonly string[] AllColumns = [.. PracticeColumns, .. PatientColumns];
    private static readonly Dictionary<string, string> Headers = CreateHeaders();

    public PatientPracticeImportData Read(Stream stream, bool isCsv)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try
        {
            var configuration = new ExcelReaderConfiguration { LeaveOpen = true };
            if (isCsv) configuration.AutodetectSeparators = [',', ';'];
            using var reader = isCsv
                ? ExcelReaderFactory.CreateCsvReader(stream, configuration)
                : ExcelReaderFactory.CreateReader(stream, configuration);

            var practiceValues = new string?[PracticeColumns.Length];
            var patients = new List<PatientPracticeImportPatient>();
            var practiceSheetFound = false;
            var patientSheetFound = false;
            var combinedSheetFound = false;

            do
            {
                if (!reader.Read()) continue;
                var columns = ReadHeader(reader);
                if (columns.Count == 0) continue;

                var hasPracticeColumns = PracticeColumns.All(columns.ContainsKey);
                var hasPatientColumns = PatientColumns.All(columns.ContainsKey);

                if (hasPracticeColumns && hasPatientColumns)
                {
                    if (combinedSheetFound || practiceSheetFound || patientSheetFound)
                        throw new PatientPracticeImportException("Gebruik één gecombineerd werkblad óf aparte werkbladen voor Praktijk en Patiënten.");
                    combinedSheetFound = true;
                    ReadPatients(reader, columns, practiceValues, patients, includePracticeValues: true);
                }
                else if (hasPracticeColumns)
                {
                    if (isCsv)
                        throw MissingColumnsMessage("CSV bevat één werkblad; daarin moeten zowel de praktijk- als patiëntkolommen staan.");
                    if (combinedSheetFound || practiceSheetFound)
                        throw new PatientPracticeImportException("Het bestand bevat meerdere werkbladen met praktijkgegevens. Gebruik één praktijkwerkblad.");
                    practiceSheetFound = true;
                    ReadPractice(reader, columns, practiceValues);
                }
                else if (hasPatientColumns)
                {
                    if (isCsv)
                        throw MissingColumnsMessage("CSV bevat één werkblad; daarin moeten zowel de praktijk- als patiëntkolommen staan.");
                    if (combinedSheetFound || patientSheetFound)
                        throw new PatientPracticeImportException("Het bestand bevat meerdere werkbladen met patiëntgegevens. Gebruik één patiëntenwerkblad.");
                    patientSheetFound = true;
                    ReadPatients(reader, columns, practiceValues, patients, includePracticeValues: false);
                }
                else if (columns.Keys.Any(key => AllColumns.Contains(key, StringComparer.OrdinalIgnoreCase)))
                {
                    throw MissingColumnsMessage("Een werkblad bevat een deel van de verplichte kolommen, maar niet alle kolommen voor Praktijk of Patiënten.");
                }
            } while (reader.NextResult());

            if (!combinedSheetFound && (!practiceSheetFound || !patientSheetFound))
            {
                var expected = isCsv
                    ? "Gebruik één CSV-werkblad met de praktijk- en patiëntgegevens."
                    : "Gebruik een gecombineerd werkblad of aparte werkbladen met praktijkgegevens en patiëntgegevens.";
                throw MissingColumnsMessage(expected);
            }

            if (patients.Count == 0) throw new PatientPracticeImportException("Het bestand bevat geen patiëntgegevens.");

            return new PatientPracticeImportData(
                practiceValues[0] ?? string.Empty,
                practiceValues[1] ?? string.Empty,
                practiceValues[2] ?? string.Empty,
                NormalizePostalCode(practiceValues[3] ?? string.Empty),
                practiceValues[4] ?? string.Empty,
                practiceValues[5] ?? string.Empty,
                patients);
        }
        catch (PatientPracticeImportException)
        {
            throw;
        }
        catch (Exception exception) when (exception is ExcelReaderException or IOException or ArgumentException or InvalidOperationException or NotSupportedException or System.Xml.XmlException)
        {
            throw new PatientPracticeImportException(isCsv
                ? "Het bestand is geen leesbaar CSV-bestand. Gebruik komma's of puntkomma's als scheidingsteken."
                : "Het bestand is geen leesbaar Excel-bestand. Kies een geldig .xlsx- of .xls-bestand.");
        }
    }

    private static Dictionary<string, int> ReadHeader(IExcelDataReader reader)
    {
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < reader.FieldCount; index++)
        {
            var normalized = NormalizeHeader(ReadText(reader.GetValue(index)));
            if (Headers.TryGetValue(normalized, out var field)) columns.TryAdd(field, index);
        }
        return columns;
    }

    private static void ReadPractice(IExcelDataReader reader, IReadOnlyDictionary<string, int> columns, string?[] practiceValues)
    {
        var dataRows = 0;
        var rowNumber = 1;
        while (reader.Read())
        {
            rowNumber++;
            if (IsEmptyRow(reader)) continue;
            if (++dataRows > 1)
                throw new PatientPracticeImportException($"Rij {rowNumber}: het werkblad met praktijkgegevens mag één praktijkrecord bevatten.");

            MergePracticeValues(reader, columns, practiceValues, rowNumber);
        }
        if (dataRows == 0) throw new PatientPracticeImportException("Het werkblad met praktijkgegevens bevat geen praktijkrecord.");
    }

    private static void ReadPatients(IExcelDataReader reader, IReadOnlyDictionary<string, int> columns,
        string?[] practiceValues, ICollection<PatientPracticeImportPatient> patients, bool includePracticeValues)
    {
        var rowNumber = 1;
        while (reader.Read())
        {
            rowNumber++;
            if (IsEmptyRow(reader)) continue;
            if (patients.Count >= MaximumRows)
                throw new PatientPracticeImportException("Het bestand mag maximaal 5.000 patiënten bevatten.");

            if (includePracticeValues) MergePracticeValues(reader, columns, practiceValues, rowNumber);
            string Value(string key) => ReadText(reader.GetValue(columns[key]));
            patients.Add(new PatientPracticeImportPatient(
                rowNumber,
                Value("firstName"), Value("lastName"), ReadDate(reader.GetValue(columns["dateOfBirth"])),
                Digits(Value("bsn")), Value("email"), Value("phone"), Value("address"),
                NormalizePostalCode(Value("postalCode")), Value("city"), Value("insurer"), Value("policyNumber")));
        }
    }

    private static void MergePracticeValues(IExcelDataReader reader, IReadOnlyDictionary<string, int> columns,
        string?[] currentValues, int rowNumber)
    {
        for (var index = 0; index < PracticeColumns.Length; index++)
        {
            if (!columns.TryGetValue(PracticeColumns[index], out var column)) continue;
            var value = ReadText(reader.GetValue(column));
            if (value.Length == 0) continue;
            if (string.IsNullOrEmpty(currentValues[index]))
            {
                currentValues[index] = value;
                continue;
            }
            if (!string.Equals(currentValues[index], value, StringComparison.OrdinalIgnoreCase))
                throw new PatientPracticeImportException($"Rij {rowNumber}: praktijkgegevens moeten overal hetzelfde zijn; vul ze één keer in of herhaal steeds dezelfde waarden.");
        }
    }

    private static bool IsEmptyRow(IExcelDataReader reader)
    {
        for (var index = 0; index < reader.FieldCount; index++)
            if (!string.IsNullOrWhiteSpace(ReadText(reader.GetValue(index)))) return false;
        return true;
    }

    private static string ReadText(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;

    private static DateOnly ReadDate(object? value)
    {
        if (value is DateTime dateTime) return DateOnly.FromDateTime(dateTime);
        var valueText = ReadText(value);
        string[] formats = ["dd-MM-yyyy", "d-M-yyyy", "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy"];
        return DateOnly.TryParseExact(valueText, formats, CultureInfo.GetCultureInfo("nl-NL"), DateTimeStyles.None, out var date)
            ? date
            : default;
    }

    private static string Digits(string value) => new(value.Where(char.IsAsciiDigit).ToArray());
    private static string NormalizePostalCode(string value) => Regex.Replace(value, @"\s+", "").ToUpperInvariant();

    private static string NormalizeHeader(string value) => new(value.Normalize(NormalizationForm.FormD)
        .Where(character => char.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(character))
        .Select(char.ToLowerInvariant).ToArray());

    private static PatientPracticeImportException MissingColumnsMessage(string detail) => new(
        $"De benodigde kolommen ontbreken of zijn onvolledig. {detail} " +
        "Praktijk: Praktijknaam, Praktijk e-mailadres, Praktijkadres, Praktijk postcode, Praktijk plaats, Praktijk telefoonnummer. " +
        "Patiënten: Voornaam, Achternaam, Geboortedatum, BSN, E-mailadres, Telefoonnummer, Adres, Postcode, Woonplaats, Zorgverzekeraar en Polisnummer.");

    private static Dictionary<string, string> CreateHeaders()
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string field, params string[] aliases)
        {
            foreach (var alias in aliases) headers[NormalizeHeader(alias)] = field;
        }

        Add("practiceName", "Praktijknaam", "PracticeName");
        Add("practiceEmail", "Praktijk e-mailadres", "Praktijk e-mail", "PracticeEmail");
        Add("practiceAddress", "Praktijkadres", "Praktijk straat en huisnummer", "PracticeAddress");
        Add("practicePostalCode", "Praktijk postcode", "PracticePostalCode");
        Add("practiceCity", "Praktijk plaats", "PracticeCity");
        Add("practicePhone", "Praktijk telefoonnummer", "PracticePhone");
        Add("firstName", "Voornaam", "FirstName");
        Add("lastName", "Achternaam", "LastName");
        Add("dateOfBirth", "Geboortedatum", "DateOfBirth");
        Add("bsn", "BSN");
        Add("email", "E-mailadres", "E-mail", "Email");
        Add("phone", "Telefoonnummer", "Phone");
        Add("address", "Adres", "Straat en huisnummer", "Address");
        Add("postalCode", "Postcode", "PostalCode");
        Add("city", "Woonplaats", "Plaats", "City");
        Add("insurer", "Zorgverzekeraar", "Insurer");
        Add("policyNumber", "Polisnummer", "PolicyNumber");
        return headers;
    }
}
