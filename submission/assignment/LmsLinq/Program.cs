using LmsLinq.Data;
using System.Globalization;
var db = LmsDb.CreateSeeded(seed: 42);

// Q01
Console.WriteLine("\n--- Q01 ---");

var readyAiCourses = db.CourseList
    .Where(course => course.Department.Code == "AI"
        && course.IsActive
        && course.CreditHours >= 3
        && course.Modules.Any(module => module.IsPublished))
    .Select(course => new
    {
        course.Code,
        course.Title,
        course.CreditHours,
        PublishedModules = course.Modules.Count(module => module.IsPublished)
    })
    .OrderByDescending(course => course.CreditHours)
    .ThenBy(course => course.Title);

foreach (var course in readyAiCourses)
{
    Console.WriteLine($"{course.Code} | {course.Title} | {course.CreditHours:0.##} | {course.PublishedModules}");
}
///////////////////////////////////////////////////////////////////////////
// Q02
Console.WriteLine("\n--- Q02 ---");

var csInstructors = db.CourseList
    .Where(course => course.Department.Code == "CS")
    .SelectMany(course => course.Sections)
    .Where(section => section.Term.TermCode == "2026-SPRING")
    .SelectMany(
        section => section.Instructors,
        (section, assignment) => new { assignment.Instructor, section.CourseId })
    .GroupBy(row => row.Instructor)
    .Select(instructorGroup => new
    {
        Name = $"{instructorGroup.Key.User.FirstName} {instructorGroup.Key.User.LastName}",
        instructorGroup.Key.AcademicTitle,
        Sections = instructorGroup.Count(),
        DifferentCourses = instructorGroup.Select(row => row.CourseId).Distinct().Count()
    })
    .OrderByDescending(instructor => instructor.Sections)
    .ThenBy(instructor => instructor.Name);

foreach (var instructor in csInstructors)
{
    Console.WriteLine($"{instructor.Name} | {instructor.AcademicTitle} | {instructor.Sections} | {instructor.DifferentCourses}");
}

///////////////////////////////////////////////////////////////
// Q03
Console.WriteLine("\n--- Q03 ---");

var termDepartmentAverages = db.EnrollmentList
    .Where(enrollment => enrollment.FinalScore.HasValue)
    .GroupBy(enrollment => new
    {
        enrollment.Section.Term.TermCode,
        enrollment.Section.Term.StartDate,
        DepartmentCode = enrollment.Section.Course.Department.Code
    })
    .Where(scoreGroup => scoreGroup.Count() >= 50)
    .Select(scoreGroup => new
    {
        scoreGroup.Key.TermCode,
        scoreGroup.Key.StartDate,
        scoreGroup.Key.DepartmentCode,
        Graded = scoreGroup.Count(),
        AverageScore = scoreGroup.Average(enrollment => enrollment.FinalScore!.Value)
    })
    .OrderBy(row => row.StartDate)
    .ThenByDescending(row => row.AverageScore);

foreach (var row in termDepartmentAverages)
{
    Console.WriteLine($"{row.TermCode} | {row.DepartmentCode} | {row.Graded} | {row.AverageScore:0.00}");
}

////////////////////////////////////////
// Q04
Console.WriteLine("\n--- Q04 ---");

var studentDebts = db.InvoiceList
    .AggregateBy(
        invoice => invoice.Student,
        (InvoiceCount: 0, Owed: 0m),
        (totals, invoice) => (
            totals.InvoiceCount + 1,
            totals.Owed + invoice.TotalAmount - invoice.PaidAmount))
    .Where(studentTotals => studentTotals.Value.Owed > 15000)
    .OrderByDescending(studentTotals => studentTotals.Value.Owed)
    .ThenBy(studentTotals => studentTotals.Key.StudentNumber);

foreach (var (student, totals) in studentDebts)
{
    Console.WriteLine($"{student.StudentNumber} | {student.User.FirstName} {student.User.LastName} | {totals.InvoiceCount} | {totals.Owed.ToString("N0", CultureInfo.InvariantCulture)}");
}

////////////////////////////////////
// Q05
Console.WriteLine("\n--- Q05 ---");

var termFinance = db.AcademicTermList
    .LeftJoin(
        db.InvoiceList,
        term => term.Id,
        invoice => invoice.TermId,
        (term, invoice) => new { Term = term, Invoice = invoice })
    .GroupBy(row => row.Term)
    .OrderBy(termGroup => termGroup.Key.StartDate)
    .Select(termGroup => new
    {
        termGroup.Key.TermCode,
        InvoiceCount = termGroup.Count(row => row.Invoice != null),
        Billed = termGroup.Sum(row => row.Invoice?.TotalAmount ?? 0),
        Collected = termGroup.Sum(row => row.Invoice?.PaidAmount ?? 0)
    });

foreach (var term in termFinance)
{
    Console.WriteLine($"{term.TermCode} | {term.InvoiceCount} | {term.Billed.ToString("N0", CultureInfo.InvariantCulture)} | {term.Collected.ToString("N0", CultureInfo.InvariantCulture)}");
}

/////////////////////////
// Q06
Console.WriteLine("\n--- Q06 ---");

var retakenCourses = db.EnrollmentList
    .GroupBy(enrollment => new { enrollment.Student.StudentNumber, CourseCode = enrollment.Section.Course.Code })
    .Select(attempts => new
    {
        attempts.Key.StudentNumber,
        attempts.Key.CourseCode,
        Attempts = attempts,
        FirstFail = attempts
            .Where(enrollment => enrollment.EnrollmentStatus.Code == "FAILED")
            .MinBy(enrollment => enrollment.Section.Term.StartDate)
    })
    .Where(row => row.FirstFail != null)
    .Select(row => new
    {
        row.StudentNumber,
        row.CourseCode,
        FirstFail = row.FirstFail!,
        LaterPass = row.Attempts
            .Where(enrollment => enrollment.EnrollmentStatus.Code == "COMPLETED"
                && enrollment.Section.Term.StartDate > row.FirstFail!.Section.Term.StartDate)
            .MinBy(enrollment => enrollment.Section.Term.StartDate)
    })
    .Where(row => row.LaterPass != null)
    .OrderBy(row => row.StudentNumber)
    .ThenBy(row => row.CourseCode);

foreach (var row in retakenCourses)
{
    Console.WriteLine($"{row.StudentNumber} | {row.CourseCode} | {row.FirstFail.Section.Term.TermCode} | {row.LaterPass!.Section.Term.TermCode} | {row.LaterPass.FinalScore:0.00}");
}
///////////////////////////////////
// Q07
Console.WriteLine("\n--- Q07 ---");
var targetStudent = db.StudentList.Single(student => student.StudentNumber == "S202000001");
var completedCourseIds = targetStudent.Enrollments
    .Where(enrollment => enrollment.EnrollmentStatus.Code == "COMPLETED")
    .Select(enrollment => enrollment.Section.CourseId);
var remainingCourses = targetStudent.Memberships
    .Where(membership => membership.IsActive)
    .SelectMany(membership => membership.Program.ProgramCourses)
    .Where(programCourse => programCourse.IsRequired)
    .ExceptBy(completedCourseIds, programCourse => programCourse.CourseId)
    .OrderBy(programCourse => programCourse.RecommendedTerm)
    .ThenBy(programCourse => programCourse.Course.Code);
foreach (var programCourse in remainingCourses)
    Console.WriteLine($"{programCourse.RecommendedTerm} | {programCourse.Course.Code} | {programCourse.Course.Title}");

/////////////////////////
// Q08
Console.WriteLine("\n--- Q08 ---");
var busiestSection = db.SectionList
    .Where(section => section.Term.TermCode == "2026-SPRING")
    .MaxBy(section => section.Enrollments.Count)!;
var instructorEmails = busiestSection.Instructors
    .Select(assignment => new { Role = "Instructor", assignment.Instructor.User.Email })
    .OrderBy(person => person.Email);
var studentEmails = busiestSection.Enrollments
    .Where(enrollment => enrollment.EnrollmentStatus.Code == "ENROLLED")
    .Select(enrollment => new { Role = "Student", enrollment.Student.User.Email })
    .OrderBy(person => person.Email);
foreach (var person in instructorEmails.UnionBy(studentEmails, person => person.Email))
    Console.WriteLine($"{busiestSection.SectionCode} | {person.Role} | {person.Email}");

/////////////////////////
// Q09
Console.WriteLine("\n--- Q09 ---");
var passedCourses = db.EnrollmentList
    .Where(enrollment => enrollment.EnrollmentStatus.Code == "COMPLETED" && enrollment.FinalScore.HasValue)
    .ToLookup(enrollment => (enrollment.StudentId, enrollment.Section.CourseId));
var missingPrerequisites = db.EnrollmentList
    .Where(enrollment => enrollment.EnrollmentStatus.Code == "ENROLLED"
        && enrollment.Section.Term.TermCode == "2026-SPRING"
        && enrollment.Section.Course.Department.Code == "CS")
    .SelectMany(
        enrollment => enrollment.Section.Course.Prerequisites,
        (enrollment, prerequisite) => new { enrollment, prerequisite })
    .Where(row => !passedCourses[(row.enrollment.StudentId, row.prerequisite.PrerequisiteCourseId)]
        .Any(attempt => attempt.FinalScore >= row.prerequisite.MinimumGradePercent))
    .OrderBy(row => row.enrollment.Section.Course.Code)
    .ThenBy(row => row.enrollment.Student.StudentNumber)
    .ThenBy(row => row.prerequisite.PrerequisiteCourse.Code);
foreach (var row in missingPrerequisites)
    Console.WriteLine($"{row.enrollment.Student.StudentNumber} | {row.enrollment.Section.Course.Code} | {row.prerequisite.PrerequisiteCourse.Code} | {row.prerequisite.MinimumGradePercent:0.##}");

/////////////////////////
// Q10
Console.WriteLine("\n--- Q10 ---");
var currentSections = db.SectionList
    .Where(section => section.Term.TermCode == "2026-SPRING")
    .ToDictionary(section => section.Id);
var overCapacitySections = db.EnrollmentList
    .Where(enrollment => enrollment.EnrollmentStatus.CountsTowardCapacity && currentSections.ContainsKey(enrollment.SectionId))
    .CountBy(enrollment => enrollment.SectionId)
    .Select(pair => new { Section = currentSections[pair.Key], Enrolled = pair.Value })
    .Where(row => row.Enrolled > row.Section.Capacity)
    .OrderByDescending(row => row.Enrolled - row.Section.Capacity)
    .ThenBy(row => row.Section.SectionCode);
foreach (var row in overCapacitySections)
    Console.WriteLine($"{row.Section.SectionCode} | {row.Section.Course.Code} | {row.Section.Capacity} | {row.Enrolled} | {row.Enrolled - row.Section.Capacity}");

/////////////////////////
// Q11
Console.WriteLine("\n--- Q11 ---");
var gradedEnrollments = db.EnrollmentList
    .Where(enrollment => enrollment.Section.Term.TermCode == "2025-SPRING"
        && enrollment.Section.Course.Department.Code == "CS"
        && enrollment.FinalGrade != null)
    .ToList();
var gradeCounts = gradedEnrollments
    .CountBy(enrollment => enrollment.FinalGrade!)
    .OrderBy(pair => pair.Key, StringComparer.Ordinal);
foreach (var (grade, students) in gradeCounts)
    Console.WriteLine($"{grade} | {students} | {(students * 100.0 / gradedEnrollments.Count).ToString("0.0", CultureInfo.InvariantCulture)}%");

/////////////////////////
// Q12
Console.WriteLine("\n--- Q12 ---");
var studyPaths = db.ProgramList
    .Where(program => program.IsActive)
    .OrderBy(program => program.Code)
    .Select(program => new
    {
        program.Code,
        Path = program.ProgramCourses
            .Where(programCourse => programCourse.IsRequired)
            .OrderBy(programCourse => programCourse.RecommendedTerm)
            .ThenBy(programCourse => programCourse.Course.Code)
            .Take(5)
            .Select(programCourse => programCourse.Course.Code)
            .Aggregate((path, courseCode) => $"{path} → {courseCode}")
    });
foreach (var program in studyPaths)
    Console.WriteLine($"{program.Code} | {program.Path}");

/////////////////////////
// Q13
Console.WriteLine("\n--- Q13 ---");
var sectionSizes = db.CourseList
    .Where(course => course.Department.Code == "CS")
    .OrderBy(course => course.Code)
    .Select(course => new
    {
        course.Code,
        Sections = course.Sections
            .Where(section => section.Term.TermCode == "2026-SPRING")
            .OrderBy(section => section.SectionCode)
            .Select(section => new
            {
                section.SectionCode,
                Students = section.Enrollments.Count
            })
            .ToList()
    })
    .Where(course => course.Sections.Count > 1);
foreach (var course in sectionSizes)
{
    var busiest = course.Sections.MaxBy(section => section.Students)!;
    var quietest = course.Sections.MinBy(section => section.Students)!;
    Console.WriteLine($"{course.Code} | {busiest.SectionCode} | {busiest.Students} | {quietest.SectionCode} | {quietest.Students}");
}

/////////////////////////
// Q14
Console.WriteLine("\n--- Q14 ---");
var examHalls = db.EnrollmentList
    .Where(enrollment => enrollment.Section.Course.Code == "CS101"
        && enrollment.Section.Term.TermCode == "2026-SPRING"
        && enrollment.EnrollmentStatus.Code == "ENROLLED")
    .Select(enrollment => enrollment.Student)
    .OrderBy(student => student.User.LastName)
    .ThenBy(student => student.User.FirstName)
    .Chunk(40)
    .Select((seats, index) => new { Hall = index + 1, Seats = seats });
foreach (var hall in examHalls)
    Console.WriteLine($"Hall {hall.Hall} | {hall.Seats.Length} | {hall.Seats[0].StudentNumber} | {hall.Seats[^1].StudentNumber}");

/////////////////////////
// Q15
Console.WriteLine("\n--- Q15 ---");
var leaderboard = db.StudentList
    .Where(student => student.CurrentGpa.HasValue)
    .OrderByDescending(student => student.CurrentGpa)
    .ThenBy(student => student.StudentNumber)
    .Index()
    .Select(row => new { Rank = row.Index + 1, Student = row.Item })
    .ToList();
var rankHundred = leaderboard.ElementAtOrDefault(99);
var pageRows = leaderboard.Skip(20).Take(10).ToList();
if (rankHundred != null) pageRows.Add(rankHundred);
foreach (var row in pageRows)
    Console.WriteLine($"{row.Rank} | {row.Student.StudentNumber} | {row.Student.User.FirstName} {row.Student.User.LastName} | {row.Student.CurrentGpa!.Value.ToString("0.00", CultureInfo.InvariantCulture)}");

/////////////////////////
// Q16
Console.WriteLine("\n--- Q16 ---");
var mostGradedCourse = db.EnrollmentList
    .Where(enrollment => enrollment.FinalScore.HasValue)
    .GroupBy(enrollment => enrollment.Section.Course)
    .MaxBy(courseGroup => courseGroup.Count())!;
var lastTerms = mostGradedCourse
    .GroupBy(enrollment => enrollment.Section.Term)
    .OrderBy(termGroup => termGroup.Key.StartDate)
    .Select(termGroup => new { termGroup.Key.TermCode, Average = termGroup.Average(enrollment => enrollment.FinalScore!.Value) })
    .TakeLast(4)
    .ToList();
var changes = lastTerms.Zip(lastTerms.Skip(1), (previous, current) => new
{
    current.TermCode,
    current.Average,
    Change = current.Average - previous.Average
});
foreach (var row in changes)
    Console.WriteLine($"{mostGradedCourse.Key.Code} | {row.TermCode} | {row.Average.ToString("0.00", CultureInfo.InvariantCulture)} | {row.Change.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture)}");

/////////////////////////
// Q17
Console.WriteLine("\n--- Q17 ---");
var walletStudentIds = db.PaymentList
    .Where(payment => payment.PaymentMethod.Code == "WALLET")
    .Select(payment => payment.Invoice.StudentId)
    .ToHashSet();
var walletDebtors = db.InvoiceList
    .Where(invoice => walletStudentIds.Contains(invoice.StudentId) && invoice.PaidAmount < invoice.TotalAmount)
    .GroupBy(invoice => invoice.Student)
    .Select(studentGroup => new
    {
        Student = studentGroup.Key,
        OpenInvoices = studentGroup.Count(),
        Remaining = studentGroup.Sum(invoice => invoice.TotalAmount - invoice.PaidAmount)
    })
    .OrderByDescending(row => row.Remaining)
    .ThenBy(row => row.Student.StudentNumber);
foreach (var row in walletDebtors)
    Console.WriteLine($"{row.Student.StudentNumber} | {row.Student.User.FirstName} {row.Student.User.LastName} | {row.OpenInvoices} | {row.Remaining.ToString("N0", CultureInfo.InvariantCulture)}");

// Q18
Console.WriteLine("\n--- Q18 ---");
var atRiskEnrollments = db.EnrollmentList
    .OrderByDescending(enrollment => enrollment.EnrolledAtUtc)
    .ThenByDescending(enrollment => enrollment.Id)
    .DistinctBy(enrollment => enrollment.StudentId)
    .Where(enrollment => enrollment.EnrollmentStatus.Code is "DROPPED" or "WITHDRAWN")
    .OrderBy(enrollment => enrollment.Student.StudentNumber);
foreach (var enrollment in atRiskEnrollments)
    Console.WriteLine($"{enrollment.Student.StudentNumber} | {enrollment.Section.Course.Code} | {enrollment.EnrollmentStatus.Name} | {enrollment.EnrolledAtUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");

/////////////////////////
// Q19
Console.WriteLine("\n--- Q19 ---");
var multipleChoiceIds = db.QuestionList
    .Where(question => question.Choices.Count > 0)
    .Select(question => question.Id)
    .ToHashSet();
var hardestQuestions = db.AttemptAnswerList
    .Where(answer => answer.SelectedChoiceId.HasValue && multipleChoiceIds.Contains(answer.QuestionId))
    .GroupBy(answer => answer.Question)
    .Where(questionGroup => questionGroup.Count() >= 50)
    .Select(questionGroup => new
    {
        Question = questionGroup.Key,
        Answers = questionGroup.Count(),
        CorrectPercent = questionGroup.Count(answer => answer.SelectedChoice!.IsCorrect) * 100.0 / questionGroup.Count()
    })
    .OrderBy(row => row.CorrectPercent)
    .ThenBy(row => row.Question.Id)
    .Take(10);
foreach (var row in hardestQuestions)
    Console.WriteLine($"{row.Question.Id} | {row.Question.Prompt[..Math.Min(30, row.Question.Prompt.Length)]}… | {row.Answers} | {row.CorrectPercent.ToString("0.0", CultureInfo.InvariantCulture)}%");

/////////////////////////
// Q20
Console.WriteLine("\n--- Q20 ---");
var firstTermFinishers = db.ProgramMembershipList
    .Where(membership => membership.IsActive)
    .Select(membership => new
    {
        membership.Program,
        membership.Student,
        FirstTermCourses = membership.Program.ProgramCourses
            .Where(programCourse => programCourse.IsRequired && programCourse.RecommendedTerm == 1)
            .ToList()
    })
    .Where(row => row.FirstTermCourses.Count > 0
        && row.FirstTermCourses.All(programCourse => row.Student.Enrollments.Any(enrollment =>
            enrollment.Section.CourseId == programCourse.CourseId
            && enrollment.EnrollmentStatus.Code == "COMPLETED"
            && enrollment.FinalScore >= programCourse.Course.PassingScore)))
    .OrderBy(row => row.Program.Code)
    .ThenBy(row => row.Student.StudentNumber);
foreach (var row in firstTermFinishers)
    Console.WriteLine($"{row.Program.Code} | {row.Student.StudentNumber} | {row.Student.User.FirstName} {row.Student.User.LastName} | {row.FirstTermCourses.Count}");
