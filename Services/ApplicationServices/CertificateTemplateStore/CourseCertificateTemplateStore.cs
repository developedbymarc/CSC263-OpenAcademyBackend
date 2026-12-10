using System.Net;
using Scriban;
using Scriban.Runtime;

namespace OpenAcademy.Services.ApplicationServices.CertificateTemplateStore;

public sealed record CourseCertificateData(
    string StudentName,
    string CourseTitle,
    string InstructorName,
    string CompletedDate);

public sealed class CourseCertificateTemplateStore
{
    private readonly Template _template;

    public CourseCertificateTemplateStore()
    {
        using var stream = typeof(CourseCertificateTemplateStore).Assembly
            .GetManifestResourceStream("certificates/CourseCompletionCertificate.template.html")
            ?? throw new InvalidOperationException("Missing course completion certificate template.");
        using var reader = new StreamReader(stream);
        var source = reader.ReadToEnd();
        _template = Template.Parse(source, "CourseCompletionCertificate.template.html");
        if (_template.HasErrors)
            throw new InvalidOperationException(string.Join("; ", _template.Messages));
    }

    public string Render(CourseCertificateData data)
    {
        var variables = new ScriptObject
        {
            ["student_name"] = WebUtility.HtmlEncode(data.StudentName),
            ["course_title"] = WebUtility.HtmlEncode(data.CourseTitle),
            ["instructor_name"] = WebUtility.HtmlEncode(data.InstructorName),
            ["completed_date"] = WebUtility.HtmlEncode(data.CompletedDate)
        };
        var context = new TemplateContext { StrictVariables = true };
        context.PushGlobal(variables);
        return _template.Render(context);
    }
}
