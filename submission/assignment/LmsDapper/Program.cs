using System.Data;
using System.Diagnostics;
using System.Globalization;
using ClosedXML.Excel;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

Console.OutputEncoding = System.Text.Encoding.UTF8;

var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json")
    .Build();

string connectionString = configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Missing connection string.");

// الداتابيز كبيرة، فبندي الأوامر وقت أطول من 30 ثانية
SqlMapper.Settings.CommandTimeout = 300;

// Status codes (tinyint columns, no lookup tables), taken from the data:
// AcademicTerms.Status: 1 = current (as the request says)
// Sections.Status:      2 = open
// Invoices.Status:      2 = issued, 3 = partially paid, 4 = paid, 5 = overdue (1 and 6 are not collectable)
// Payments.Status:      2 = completed, Payments.Kind: 1 = payment
// Users.Status:         1 = active
int[] unpaidStatuses = [2, 3, 5];
const byte PaidInvoiceStatus = 4;

const string CurrentTermSql =
    "SELECT TOP (1) Id FROM delivery.AcademicTerms WHERE Status = @Status ORDER BY StartDate DESC";

// D01
Console.WriteLine("\n--- D01 ---");
{
    using var connection = new SqlConnection(connectionString);

    async Task PrintPage(int page, string? departmentCode, string? titleWord, decimal? minimumHours)
    {
        var parameters = new DynamicParameters();
        var filters = new List<string>();

        if (departmentCode != null)
        {
            filters.Add("d.Code = @DepartmentCode");
            parameters.Add("DepartmentCode", departmentCode);
        }
        if (titleWord != null)
        {
            filters.Add("c.Title LIKE @TitlePattern");
            parameters.Add("TitlePattern", $"%{titleWord}%");
        }
        if (minimumHours != null)
        {
            filters.Add("c.CreditHours >= @MinimumHours");
            parameters.Add("MinimumHours", minimumHours);
        }

        parameters.Add("Offset", (page - 1) * 10);
        parameters.Add("PageSize", 10);

        string where = filters.Count > 0 ? "WHERE " + string.Join(" AND ", filters) : "";

        // only fixed text is added to the SQL, every value is a parameter
        string sql = $"""
            SELECT c.Code, c.Title, c.CreditHours, d.Name AS DepartmentName
            FROM academic.Courses c
            JOIN academic.Departments d ON d.Id = c.DepartmentId
            {where}
            ORDER BY c.Title, c.Id
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """;

        var courses = await connection.QueryAsync<CourseRow>(sql, parameters);
        foreach (var course in courses)
            Console.WriteLine($"{page} | {course.Code} | {course.Title} | {course.CreditHours:0.##} | {course.DepartmentName}");
    }

    await PrintPage(1, "CS", "data", 3);
    await PrintPage(2, null, null, null);
}

// D02
Console.WriteLine("\n--- D02 ---");
{
    using var connection = new SqlConnection(connectionString);

    string? realEmail = await connection.QueryFirstOrDefaultAsync<string>(
        "SELECT TOP (1) Email FROM [identity].Users WHERE IsDeleted = @IsDeleted ORDER BY Id",
        new { IsDeleted = false });

    // SingleOrDefault and not FirstOrDefault: an e-mail must belong to one user only.
    // If two rows come back, that is a data bug and it should fail loudly, not log in a random one.
    foreach (var email in new[] { realEmail, "ghost@simulation.academy" })
    {
        var user = await connection.QuerySingleOrDefaultAsync<LoginUser>(
            "SELECT Id, FirstName, Status FROM [identity].Users WHERE Email = @Email AND IsDeleted = @IsDeleted",
            new { Email = email, IsDeleted = false });

        Console.WriteLine(user is null ? "wrong e-mail or password" : $"welcome {user.FirstName}");
    }
}

// D03
Console.WriteLine("\n--- D03 ---");
{
    using var connection = new SqlConnection(connectionString);

    int? existingId = await connection.QueryFirstOrDefaultAsync<int?>(
        "SELECT Id FROM academic.Courses WHERE Code = @Code", new { Code = "CS999" });

    if (existingId is null)
    {
        int newId = await connection.ExecuteScalarAsync<int>(
            """
            INSERT INTO academic.Courses
                (DepartmentId, Code, Title, CreditHours, PassingScore, IsActive, CreatedAtUtc, Price)
            OUTPUT INSERTED.Id
            SELECT Id, @Code, @Title, @CreditHours, @PassingScore, @IsActive, SYSUTCDATETIME(), @Price
            FROM academic.Departments
            WHERE Code = @DepartmentCode
            """,
            new { Code = "CS999", Title = "Cloud Security", CreditHours = 3m, PassingScore = 60m, IsActive = true, Price = 0m, DepartmentCode = "CS" });
        Console.WriteLine($"create | created CS999, Id {newId}");
    }
    else
    {
        Console.WriteLine($"create | CS999 already exists (Id {existingId})");
    }

    int changedRows = await connection.ExecuteAsync(
        """
        UPDATE academic.Courses
        SET Title = @Title, CreditHours = @CreditHours
        WHERE Code = @Code AND (Title <> @Title OR CreditHours <> @CreditHours)
        """,
        new { Code = "CS999", Title = "Cloud Security Engineering", CreditHours = 4m });

    Console.WriteLine(changedRows == 0
        ? "update | 0 rows updated: already up to date"
        : $"update | {changedRows} row updated");

    var saved = await connection.QuerySingleAsync<Course>(
        "SELECT Id, Code, Title, CreditHours FROM academic.Courses WHERE Code = @Code", new { Code = "CS999" });
    Console.WriteLine($"verify | {saved.Code} | {saved.Title} | {saved.CreditHours:0.##} h");
}

// D04
Console.WriteLine("\n--- D04 ---");
{
    using var connection = new SqlConnection(connectionString);

    int currentTermId = await connection.QuerySingleAsync<int>(CurrentTermSql, new { Status = 1 });

    var dashboard = await connection.QuerySingleAsync<Dashboard>(
        """
        SELECT
            (SELECT COUNT(*) FROM [identity].StudentProfiles sp
             JOIN [identity].Users u ON u.Id = sp.UserId
             WHERE u.Status = @ActiveUser AND u.IsDeleted = @IsDeleted) AS ActiveStudents,
            (SELECT COUNT(*) FROM delivery.Sections
             WHERE TermId = @TermId AND Status = @OpenSection) AS OpenSections,
            (SELECT COUNT(*) FROM finance.Invoices
             WHERE Status IN @UnpaidStatuses AND TotalAmount > PaidAmount) AS UnpaidInvoices
        """,
        new { ActiveUser = 1, IsDeleted = false, TermId = currentTermId, OpenSection = 2, UnpaidStatuses = unpaidStatuses });

    Console.WriteLine($"{dashboard.ActiveStudents} | {dashboard.OpenSections} | {dashboard.UnpaidInvoices}");
}

// D05
Console.WriteLine("\n--- D05 ---");
{
    var oldLines = new List<string>();
    var newLines = new List<string>();
    int currentTermId;

    using (var connection = new SqlConnection(connectionString))
        currentTermId = await connection.QuerySingleAsync<int>(CurrentTermSql, new { Status = 1 });

    // ---------- old version (as it is) ----------
    var oldWatch = Stopwatch.StartNew();
    {
        using var connection = new SqlConnection(connectionString);
        var sections = await connection.QueryAsync<Section>(
            "SELECT * FROM delivery.Sections WHERE TermId = @TermId",
            new { TermId = currentTermId });
        foreach (var section in sections)
        {
            var course = await connection.QueryFirstAsync<Course>(
                "SELECT * FROM academic.Courses WHERE Id = @Id",
                new { Id = section.CourseId });
            var students = await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM delivery.Enrollments WHERE SectionId = @Id",
                new { Id = section.Id });
            var line = $"{section.SectionCode} | {course.Code} | {course.Title} | {students}";
            Console.WriteLine(line);
            oldLines.Add(line);
        }
    }
    oldWatch.Stop();

    // Problem: N+1 queries. One query for the sections, then TWO more for every section,
    // so 760 sections mean 1,521 round trips. The bigger the term, the more round trips.
    // SELECT * also brings columns that are never used.

    // ---------- new version: one query ----------
    var newWatch = Stopwatch.StartNew();
    {
        using var connection = new SqlConnection(connectionString);
        var rows = await connection.QueryAsync<SectionLine>(
            """
            SELECT s.SectionCode, c.Code, c.Title, COUNT(e.Id) AS Students
            FROM delivery.Sections s
            JOIN academic.Courses c ON c.Id = s.CourseId
            LEFT JOIN delivery.Enrollments e ON e.SectionId = s.Id
            WHERE s.TermId = @TermId
            GROUP BY s.Id, s.SectionCode, c.Code, c.Title
            ORDER BY s.Id
            """,
            new { TermId = currentTermId });
        foreach (var row in rows)
        {
            var line = $"{row.SectionCode} | {row.Code} | {row.Title} | {row.Students}";
            Console.WriteLine(line);
            newLines.Add(line);
        }
    }
    newWatch.Stop();

    Console.WriteLine($"old | {oldLines.Count} rows | took {oldWatch.ElapsedMilliseconds} ms");
    Console.WriteLine($"new | {newLines.Count} rows | took {newWatch.ElapsedMilliseconds} ms");
    Console.WriteLine($"same rows: {oldLines.Order().SequenceEqual(newLines.Order())}");
}

// D06
Console.WriteLine("\n--- D06 ---");
{
    using var connection = new SqlConnection(connectionString);
    int currentTermId = await connection.QuerySingleAsync<int>(CurrentTermSql, new { Status = 1 });

    var sections = await connection.QueryAsync<Section, Course, Section>(
        """
        SELECT s.Id, s.SectionCode, s.CourseId, c.Id, c.Code, c.Title
        FROM delivery.Sections s
        JOIN academic.Courses c ON c.Id = s.CourseId
        WHERE s.TermId = @TermId
        ORDER BY s.SectionCode
        """,
        (section, course) =>
        {
            section.Course = course;
            return section;
        },
        new { TermId = currentTermId });

    foreach (var section in sections)
        Console.WriteLine($"{section.SectionCode} → {section.Course!.Title}");

    // Dapper's default splitOn is "Id": the second "Id" column (c.Id) is where Course starts.
}

// D07
Console.WriteLine("\n--- D07 ---");
{
    using var connection = new SqlConnection(connectionString);
    int currentTermId = await connection.QuerySingleAsync<int>(CurrentTermSql, new { Status = 1 });

    var invoices = (await connection.QueryAsync<Invoice, StudentProfile, User, Invoice>(
        """
        SELECT TOP (10) i.Id, i.InvoiceNumber, i.TotalAmount, i.PaidAmount,
               sp.StudentNumber,
               u.FirstName, u.LastName, u.Email
        FROM finance.Invoices i
        JOIN [identity].StudentProfiles sp ON sp.Id = i.StudentId
        JOIN [identity].Users u ON u.Id = sp.UserId
        WHERE i.TermId = @TermId AND i.Status IN @UnpaidStatuses AND i.TotalAmount > i.PaidAmount
        ORDER BY i.TotalAmount - i.PaidAmount DESC, i.Id
        """,
        (invoice, student, user) =>
        {
            student.User = user;
            invoice.Student = student;
            return invoice;
        },
        new { TermId = currentTermId, UnpaidStatuses = unpaidStatuses },
        splitOn: "StudentNumber,FirstName")).ToList();

    if (invoices.Count == 0)
        Console.WriteLine("no unpaid invoices in the current term");

    foreach (var invoice in invoices)
    {
        var student = invoice.Student!;
        Console.WriteLine($"{invoice.InvoiceNumber} | {student.StudentNumber} | {student.User!.FirstName} {student.User.LastName} | {student.User.Email} | {invoice.TotalAmount - invoice.PaidAmount:0.00}");
    }

    // Without splitOn Dapper looks for a column named "Id" to start StudentProfile and User.
    // There is none after i.Id, so it throws: "When using the multi-mapping APIs ensure you set the splitOn param".
}

// D08
Console.WriteLine("\n--- D08 ---");
{
    using var connection = new SqlConnection(connectionString);
    await connection.OpenAsync();

    var target = await connection.QueryFirstOrDefaultAsync<PayTarget>(
        """
        SELECT TOP (1) i.Id, i.InvoiceNumber, i.TotalAmount - i.PaidAmount AS Remaining, i.CurrencyCode, sp.UserId
        FROM finance.Invoices i
        JOIN [identity].StudentProfiles sp ON sp.Id = i.StudentId
        WHERE i.Status IN @UnpaidStatuses AND i.TotalAmount > i.PaidAmount
        ORDER BY COALESCE(i.IssuedAtUtc, i.CreatedAtUtc), i.Id
        """,
        new { UnpaidStatuses = unpaidStatuses })
        ?? throw new InvalidOperationException("No unpaid invoice.");

    const string RemainingSql = "SELECT TotalAmount - PaidAmount FROM finance.Invoices WHERE Id = @Id";

    async Task Pay(string label, decimal amount)
    {
        if (amount <= 0)
        {
            Console.WriteLine($"{label} | rejected: amount must be more than 0");
            return;
        }

        using var transaction = connection.BeginTransaction();

        long paymentId = await connection.ExecuteScalarAsync<long>(
            """
            INSERT INTO finance.Payments
                (InvoiceId, PaymentMethodId, Amount, CurrencyCode, ExternalReference, PaidAtUtc, CreatedByUserId, CreatedAtUtc, Kind, Status)
            OUTPUT INSERTED.Id
            SELECT @InvoiceId, Id, @Amount, @CurrencyCode, @Reference, SYSUTCDATETIME(), @UserId, SYSUTCDATETIME(), @Kind, @Status
            FROM ref.PaymentMethods
            WHERE Code = @MethodCode
            """,
            new { InvoiceId = target.Id, Amount = amount, target.CurrencyCode, Reference = $"D08-{Guid.NewGuid():N}", target.UserId, Kind = 1, Status = 2, MethodCode = "CASH" },
            transaction);

        int updated = await connection.ExecuteAsync(
            "UPDATE finance.Invoices SET PaidAmount = PaidAmount + @Amount WHERE Id = @Id AND TotalAmount - PaidAmount >= @Amount",
            new { target.Id, Amount = amount }, transaction);

        if (updated == 0)
        {
            transaction.Rollback();
            int payments = await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM finance.Payments WHERE InvoiceId = @Id", new { target.Id });
            Console.WriteLine($"{label} | rolled back: payment is more than the remaining amount (payments still {payments})");
            return;
        }

        decimal left = await connection.ExecuteScalarAsync<decimal>(RemainingSql, new { target.Id }, transaction);

        if (left == 0)
        {
            await connection.ExecuteAsync(
                "UPDATE finance.Invoices SET Status = @Status WHERE Id = @Id",
                new { Status = PaidInvoiceStatus, target.Id }, transaction);
        }

        transaction.Commit();

        Console.WriteLine(left == 0
            ? $"{label} | payment {paymentId} recorded, invoice {target.InvoiceNumber} is fully paid"
            : $"{label} | payment {paymentId} recorded, remaining {left:0.00} EGP");
    }

    await Pay("pay 500", 500);
    await Pay("pay too much", await connection.ExecuteScalarAsync<decimal>(RemainingSql, new { target.Id }) + 100);
    await Pay("pay 0", 0);
    await Pay("pay the rest", await connection.ExecuteScalarAsync<decimal>(RemainingSql, new { target.Id }));
}

// D09
Console.WriteLine("\n--- D09 ---");
{
    using var connection = new SqlConnection(connectionString);

    var stats = await connection.QueryAsync<TermStats>(
        """
        SELECT CONCAT(t.AcademicYear, '-', t.TermCode) AS TermCode,
               SUM(CASE WHEN es.Code = @Enrolled THEN 1 ELSE 0 END) AS Enrolled,
               SUM(CASE WHEN es.Code = @Completed THEN 1 ELSE 0 END) AS Completed,
               SUM(CASE WHEN es.Code = @Failed THEN 1 ELSE 0 END) AS Failed,
               AVG(e.FinalScore) AS AverageScore
        FROM delivery.Enrollments e
        JOIN ref.EnrollmentStatuses es ON es.Id = e.EnrollmentStatusId
        JOIN delivery.Sections s ON s.Id = e.SectionId
        JOIN academic.Courses c ON c.Id = s.CourseId
        JOIN delivery.AcademicTerms t ON t.Id = s.TermId
        WHERE c.Code = @CourseCode
        GROUP BY t.Id, t.AcademicYear, t.TermCode, t.StartDate
        HAVING COUNT(*) >= @Minimum
        ORDER BY t.StartDate
        """,
        new { Enrolled = "ENROLLED", Completed = "COMPLETED", Failed = "FAILED", CourseCode = "CS101", Minimum = 20 });

    foreach (var row in stats)
        Console.WriteLine($"{row.TermCode} | {row.Enrolled} | {row.Completed} | {row.Failed} | {row.AverageScore:0.00}");
}

// D10
Console.WriteLine("\n--- D10 ---");
{
    using var connection = new SqlConnection(connectionString);
    string[] codes = ["CS999", "OLD101", "OLD102"];

    foreach (var run in new[] { "first", "second" })
    {
        int retired = await connection.ExecuteAsync(
            "UPDATE academic.Courses SET IsActive = @NewValue WHERE Code IN @Codes AND IsActive = @OldValue",
            new { NewValue = false, OldValue = true, Codes = codes });
        Console.WriteLine($"{run} | {retired} course{(retired == 1 ? "" : "s")} retired");
    }
}

// B01
Console.WriteLine("\n--- B01 ---");
{
    // find LmsLinq/student-updates.xlsx starting from the output folder and going up
    var folder = new DirectoryInfo(AppContext.BaseDirectory);
    while (folder != null && !File.Exists(Path.Combine(folder.FullName, "LmsLinq", "student-updates.xlsx")))
        folder = folder.Parent;
    if (folder == null)
        throw new FileNotFoundException("student-updates.xlsx was not found.");

    using var connection = new SqlConnection(connectionString);
    await connection.OpenAsync();

    // all existing students, loaded once (IN @Numbers would break the 2,100 parameter limit)
    var currentGpas = (await connection.QueryAsync<(string StudentNumber, decimal? CurrentGpa)>(
            "SELECT StudentNumber, CurrentGpa FROM [identity].StudentProfiles"))
        .ToDictionary(row => row.StudentNumber, row => row.CurrentGpa, StringComparer.OrdinalIgnoreCase);
    var existingNumbers = new HashSet<string>(currentGpas.Keys, StringComparer.OrdinalIgnoreCase);

    var updates = new Dictionary<string, (decimal? Gpa, string? Phone)>(StringComparer.OrdinalIgnoreCase);
    int rowsInFile = 0, unknownNumbers = 0, invalidGpas = 0, duplicates = 0;

    using var workbook = new XLWorkbook(Path.Combine(folder.FullName, "LmsLinq", "student-updates.xlsx"));

    foreach (var row in workbook.Worksheet("Students").RowsUsed().Skip(1))
    {
        rowsInFile++;
        string studentNumber = row.Cell(1).GetString().Trim();

        if (!existingNumbers.Contains(studentNumber))
        {
            unknownNumbers++;
            Console.WriteLine($"rejected row {row.RowNumber()}: unknown student number {studentNumber}");
            continue;
        }

        string gpaText = row.Cell(2).Value.ToString(CultureInfo.InvariantCulture).Trim();
        decimal? gpa = null;
        if (gpaText.Length > 0)
        {
            if (!decimal.TryParse(gpaText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                || parsed < 0 || parsed > 4)
            {
                invalidGpas++;
                Console.WriteLine($"rejected row {row.RowNumber()}: invalid GPA {gpaText}");
                continue;
            }
            gpa = Math.Round(parsed, 2);
        }

        string phone = row.Cell(3).GetString().Trim();

        if (updates.ContainsKey(studentNumber))
            duplicates++;

        // empty GPA keeps the current one, empty phone is saved as NULL, last valid row wins
        updates[studentNumber] = (gpa ?? currentGpas[studentNumber], phone.Length == 0 ? null : phone);
    }

    var table = new DataTable();
    table.Columns.Add("StudentNumber", typeof(string));
    table.Columns.Add("CurrentGpa", typeof(decimal));
    table.Columns.Add("EmergencyContactPhone", typeof(string));
    foreach (var (studentNumber, update) in updates)
        table.Rows.Add(studentNumber, (object?)update.Gpa ?? DBNull.Value, (object?)update.Phone ?? DBNull.Value);

    RepoDb.SqlServerGlobalConfiguration.UseSqlServer(RepoDb.GlobalConfiguration.Setup());

    using var transaction = connection.BeginTransaction();
    int updatedRows = await RepoDb.SqlConnectionExtension.BulkUpdateAsync(
        connection,
        "[identity].[StudentProfiles]",
        table,
        qualifiers: RepoDb.Field.From("StudentNumber"),
        bulkCopyTimeout: 600,
        transaction: transaction);
    transaction.Commit();

    Console.WriteLine($"Rows in file | {rowsInFile:N0}");
    Console.WriteLine($"Rejected | {unknownNumbers + invalidGpas} ({unknownNumbers} unknown student number, {invalidGpas} invalid GPA)");
    Console.WriteLine($"Duplicates removed | {duplicates}");
    Console.WriteLine($"Sent to database | {table.Rows.Count:N0}");
    Console.WriteLine($"Updated in database | {updatedRows:N0}");
}

record CourseRow(string Code, string Title, decimal CreditHours, string DepartmentName);
record LoginUser(long Id, string FirstName, byte Status);
record Dashboard(int ActiveStudents, int OpenSections, int UnpaidInvoices);
record TermStats(string TermCode, int Enrolled, int Completed, int Failed, decimal? AverageScore);

class Course
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public decimal CreditHours { get; set; }
}

class Section
{
    public long Id { get; set; }
    public int CourseId { get; set; }
    public string SectionCode { get; set; } = "";
    public Course? Course { get; set; }
}

class SectionLine
{
    public string SectionCode { get; set; } = "";
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public int Students { get; set; }
}

class Invoice
{
    public long Id { get; set; }
    public string InvoiceNumber { get; set; } = "";
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public StudentProfile? Student { get; set; }
}

class StudentProfile
{
    public string StudentNumber { get; set; } = "";
    public User? User { get; set; }
}

class User
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Email { get; set; } = "";
}

class PayTarget
{
    public long Id { get; set; }
    public string InvoiceNumber { get; set; } = "";
    public decimal Remaining { get; set; }
    public string CurrencyCode { get; set; } = "";
    public long UserId { get; set; }
}
