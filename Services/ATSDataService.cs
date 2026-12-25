using Erp_Aits.Models;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class ATSDataService(ErpNextService erp)
{
    private readonly ErpNextListReader _reader = new(erp.GetAsync);

    public async Task<List<ATSJobOpening>> JobsAsync() => (await _reader.ReadAsync("ATS Job Opening", "[\"*\"]"))
        .Select(Job).OrderBy(row => row.JobTitle).ThenBy(row => row.ErpNextId).ToList();
    public async Task<List<ATSCandidate>> CandidatesAsync() => (await _reader.ReadAsync("ATS Candidate", "[\"*\"]"))
        .Select(Candidate).OrderByDescending(row => row.ATSScore).ThenBy(row => row.CandidateName).ToList();
    public async Task<ATSJobOpening> JobAsync(string name) => Job(await DocumentAsync("ATS Job Opening", name));
    public async Task<ATSCandidate> CandidateAsync(string name) => Candidate(await DocumentAsync("ATS Candidate", name));

    private async Task<JObject> DocumentAsync(string doctype, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A record identifier is required.");
        return JObject.Parse(await erp.GetAsync("/api/resource/" + Uri.EscapeDataString(doctype) + "/" + Uri.EscapeDataString(name)))["data"] as JObject
            ?? throw new InvalidOperationException("The requested ATS document was not returned.");
    }

    private static string Text(JToken row, string field) => row.Value<string>(field) ?? "";
    private static string Required(JToken row, string field) => !string.IsNullOrWhiteSpace(Text(row, field))
        ? Text(row, field) : throw new InvalidOperationException("Missing ATS field: " + field);
    private static string OptionalText(JToken row, string field) => row[field] is JArray values
        ? string.Join(", ", values.Select(value => value["skill"]?.ToString()).Where(value => !string.IsNullOrWhiteSpace(value))) : Text(row, field);

    public static ATSJobOpening Job(JToken row) => new()
    {
        ErpNextId = Required(row, "name"), ATSJobOpeningCode = Required(row, "name"),
        JobTitle = Required(row, "job_title"), Department = Text(row, "department"), Status = Text(row, "status"),
        OpenPositions = row.Value<int?>("open_positions") ?? 0,
        ExperienceRequired = Text(row, "experience_required"), RequiredSkills = OptionalText(row, "required_skills"),
        JobDescription = Text(row, "job_description"), HiringManager = Text(row, "hiring_manager")
    };

    public static ATSCandidate Candidate(JToken row) => new()
    {
        ErpNextId = Required(row, "name"), ATSCandidateCode = Required(row, "name"),
        CandidateName = Required(row, "candidate_name"), AppliedJob = Text(row, "applied_job"),
        Email = Text(row, "email"), CandidateStatus = Text(row, "candidate_status"), Phone = Text(row, "phone"),
        Source = Text(row, "source"), ResumeAttachment = Text(row, "resume_attachment"),
        ResumeParseStatus = Text(row, "resume_parse_status"), Skills = OptionalText(row, "skills"),
        Experience = Text(row, "experience"), CurrentCompany = Text(row, "current_company"),
        ExpectedSalary = row.Value<decimal?>("expected_salary"), NoticePeriod = Text(row, "notice_period"),
        RecruiterNotes = Text(row, "recruiter_notes"), InterviewRating = row.Value<int?>("interview_rating"),
        ATSScore = row.Value<int?>("ats_score") ?? 0,
        SkillMatrix = (row["skill_matrix"] as JArray ?? new JArray()).Select(skill => new ATSCandidateSkill
        {
            Skill = Text(skill, "skill"), Experience = Text(skill, "experience"), Rating = skill.Value<int?>("rating")
        }).ToList()
    };

    public Task<string> CreateJobAsync(ATSJobOpening model) => CreateAsync("ATS Job Opening", new JObject
    {
        ["job_title"] = model.JobTitle, ["open_positions"] = model.OpenPositions, ["department"] = model.Department,
        ["experience_required"] = model.ExperienceRequired, ["status"] = model.Status,
        ["required_skills"] = model.RequiredSkills, ["job_description"] = model.JobDescription, ["hiring_manager"] = model.HiringManager
    });

    public Task<string> CreateCandidateAsync(ATSCandidate model) => CreateAsync("ATS Candidate", new JObject
    {
        ["candidate_name"] = model.CandidateName, ["applied_job"] = model.AppliedJob, ["email"] = model.Email,
        ["candidate_status"] = model.CandidateStatus, ["phone"] = model.Phone, ["source"] = model.Source,
        ["resume_attachment"] = model.ResumeAttachment, ["skills"] = model.Skills, ["experience"] = model.Experience,
        ["current_company"] = model.CurrentCompany, ["expected_salary"] = model.ExpectedSalary,
        ["notice_period"] = model.NoticePeriod, ["recruiter_notes"] = model.RecruiterNotes,
        ["interview_rating"] = model.InterviewRating,
        ["skill_matrix"] = new JArray((model.SkillMatrix ?? []).Where(skill => !string.IsNullOrWhiteSpace(skill.Skill))
            .Select(skill => new JObject { ["skill"] = skill.Skill, ["experience"] = skill.Experience, ["rating"] = skill.Rating }))
        // Scores and parser status are owned by the ATS processing on the server.
    });

    private async Task<string> CreateAsync(string doctype, JObject payload)
    {
        // Custom ATS schemas vary. Reject unsupported supplied fields before a
        // write rather than letting the API silently discard submitted details.
        var metadata = await DocumentAsync("DocType", doctype);
        var fields = (metadata["fields"] as JArray
            ?? throw new InvalidOperationException("ATS field definitions were not returned."))
            .OfType<JObject>().Where(field => field.Value<string>("fieldname") != null)
            .ToDictionary(field => field.Value<string>("fieldname")!, StringComparer.Ordinal);
        foreach (var property in payload.Properties().ToList())
        {
            var value = property.Value;
            if (value.Type == JTokenType.Null || value.Type == JTokenType.String && string.IsNullOrWhiteSpace(value.ToString())
                || value is JArray array && array.Count == 0) { property.Remove(); continue; }
            if (!fields.TryGetValue(property.Name, out var definition) || definition.Value<int?>("read_only") == 1)
                throw new InvalidOperationException("The ATS schema does not accept field " + property.Name);
            if (value is JArray children)
            {
                if (definition.Value<string>("fieldtype") != "Table")
                    throw new InvalidOperationException("ATS child field is not a table.");
                var childMetadata = await DocumentAsync("DocType", Required(definition, "options"));
                var allowed = (childMetadata["fields"] as JArray ?? new JArray())
                    .Select(field => field.Value<string>("fieldname")).ToHashSet(StringComparer.Ordinal);
                foreach (var child in children.OfType<JObject>())
                    foreach (var childProperty in child.Properties().ToList())
                    {
                        if (childProperty.Value.Type == JTokenType.Null) childProperty.Remove();
                        else if (!allowed.Contains(childProperty.Name)) throw new InvalidOperationException("Unsupported ATS skill field.");
                    }
            }
        }
        var response = JObject.Parse(await erp.PostAsync("/api/resource/" + Uri.EscapeDataString(doctype), payload));
        return response["data"]?.Value<string>("name")
            ?? throw new InvalidOperationException("The saved ATS record identifier was not returned.");
    }
}
