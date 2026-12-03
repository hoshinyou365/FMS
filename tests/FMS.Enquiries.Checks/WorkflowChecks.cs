using System.Net;
using System.Text.RegularExpressions;
using FMS.Models;
using FMS.Services;
using Microsoft.EntityFrameworkCore;

internal static class WorkflowChecks
{
    private static void Check(bool result, string message)
    {
        if (!result) throw new InvalidOperationException(message);
        Console.WriteLine("PASS: " + message);
    }

    public static void Transitions()
    {
        using var db = new DBDesignTimeFactory().CreateDbContext([]);
        Check(!db.Database.HasPendingModelChanges(), "Migration snapshot matches the model");
        foreach (var customer in new[] { true, false })
            Check(ProjectTasks.Summaries(db, db.JobRequests, customer, 1).ToQueryString().Contains("ProjectMilestones"),
                $"SQL Server translates the {(customer ? "customer" : "freelancer")} task query");

        var job = new JobRequest { JobRequestId = 1, CustomerId = 1, HiredFreelancerId = 4, Title = "Campaign", Description = "Brief", Status = JobRequestStatus.Closed };
        var step = new ProjectMilestone { ProjectMilestoneId = 7, JobRequestId = 1, Title = "Artwork" };
        var history = new List<ProjectUpdate>();
        WorkspaceTask Next(bool customer) => new ProjectTaskState
        {
            Id = 1, Title = job.Title, Status = job.Status, HiredId = 4, ContractStatus = ProjectContractStatus.Active,
            Steps = [new(step.ProjectMilestoneId, step.Title, step.Status)]
        }.Next(customer, customer ? 1 : 4);

        void Submit(int actor, MilestoneStatus status, string note, long? version = null) =>
            history.Add(StepWorkflow.Record(job, step, actor, version ?? step.UpdatedAtUtc.Ticks, status, note));
        void Reject(int actor, MilestoneStatus status, long version, string message)
        {
            var count = history.Count;
            var stamp = step.UpdatedAtUtc;
            try { Submit(actor, status, "Duplicate", version); }
            catch (InvalidOperationException) { Check(history.Count == count && step.UpdatedAtUtc == stamp, message); return; }
            throw new InvalidOperationException(message);
        }
        Check(Next(false).Label == "Update progress", "Freelancer sees the next unfinished step");
        Submit(4, MilestoneStatus.Completed, "First design");
        var firstSubmission = step.UpdatedAtUtc.Ticks;
        Check(Next(true).Label == "Review submission" && Next(true).Url == "/Jobs/Step/7", "Customer receives the submitted step");
        Check(Next(false).Label == "Submit final project" && Next(false).Message.Contains("review Artwork"),
            "Freelancer sees the submitted step awaiting review alongside the eligible final submission");
        Reject(4, MilestoneStatus.Completed, firstSubmission, "Repeating a submission cannot add history");
        job.FinalSubmittedAtUtc = DateTime.UtcNow;
        Submit(1, MilestoneStatus.RevisionRequested, "Increase the headline size");
        Check(job.FinalSubmittedAtUtc == null && step.ProgressUpdate == "First design" && history.Last().Content == "Increase the headline size",
            "Revision reopens final submission and preserves feedback beside the original work");
        Check(Next(false).Label == "Revise submission" && Next(false).Url == "/Jobs/Step/7", "Freelancer returns to the same step");
        Submit(4, MilestoneStatus.InProgress, "Updating the headline");
        Submit(4, MilestoneStatus.Completed, "Revised design");
        Reject(1, MilestoneStatus.Approved, firstSubmission, "An old review form cannot approve a newer submission");
        Reject(4, MilestoneStatus.Approved, step.UpdatedAtUtc.Ticks, "Freelancer cannot approve their own work");
        Submit(1, MilestoneStatus.Approved, "Approved");
        Check(Next(false).Label == "Submit final project" && history.Last().Kind == ProjectUpdateKind.MilestoneApproved,
            "Customer approval hands the finished project back for final submission");
    }

    public static async Task HttpAsync(HttpClient customer, HttpClient freelancer, HttpClient other, HttpClient admin, DbContextOptions<DB> options)
    {
        const string title = "Workflow check campaign";
        async Task<string> Page(HttpClient actor, string url) => await actor.GetStringAsync(url);
        static string Field(string page, string name)
        {
            var match = Regex.Match(page, $"name=\"{name}\"[^>]*value=\"([^\"]*)\"");
            return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value) : throw new Exception("Missing " + name);
        }
        async Task<string> Post(HttpClient actor, string page, string action, Dictionary<string, string> fields)
        {
            fields["__RequestVerificationToken"] = Field(page, "__RequestVerificationToken");
            using var result = await actor.PostAsync(action, new FormUrlEncodedContent(fields));
            Check(result.StatusCode == HttpStatusCode.Redirect, action + " returns to a task page");
            return result.Headers.Location!.ToString();
        }

        var create = await Page(customer, "/Jobs/Create");
        var fields = new Dictionary<string, string> { ["CreationKey"] = Field(create, "CreationKey"), ["Title"] = title,
            ["Description"] = "Prepare campaign artwork", ["ProgressTemplateKey"] = "custom", ["ProgressSteps[0].Title"] = "Artwork" };
        var jobPage = await Post(customer, create, "/Jobs/Create", fields);
        Check(await Post(customer, create, "/Jobs/Create", fields) == jobPage, "Repeated publication opens the same job");
        await using var db = new DB(options);
        var job = await db.JobRequests.AsNoTracking().SingleAsync(j => j.Title == title);
        var id = job.JobRequestId.ToString();
        await Post(freelancer, await Page(freelancer, jobPage), "/Jobs/SubmitProposal", new()
            { ["JobRequestId"] = id, ["CoverLetter"] = "Campaign proposal", ["BidAmount"] = "300", ["EstimatedDays"] = "7" });
        Check((await Page(customer, "/Account/CustomerDashboard")).Contains("Compare proposals"), "Customer dashboard exposes hiring");
        var hire = await Page(customer, jobPage);
        var contract = await Post(customer, hire, "/Jobs/Hire", new()
            { ["jobRequestId"] = id, ["proposalId"] = Field(hire, "proposalId"), ["version"] = Field(hire, "version") });
        async Task AcceptBoth(string contractPage)
        {
            foreach (var actor in new[] { customer, freelancer })
                await Post(actor, await Page(actor, contractPage), "/Contracts/Accept", new() { ["id"] = contractPage.Split('/').Last() });
        }
        await AcceptBoth(contract);
        var step = await db.ProjectMilestones.AsNoTracking().SingleAsync(s => s.JobRequestId == job.JobRequestId);
        var stepUrl = "/Jobs/Step/" + step.ProjectMilestoneId;
        Check((await other.GetAsync(stepUrl)).StatusCode == HttpStatusCode.NotFound, "Unrelated customer cannot open the step");
        async Task<string> Submit(string note)
        {
            var page = await Page(freelancer, stepUrl);
            return await Post(freelancer, page, "/Jobs/UpdateJobStepProgress", new() { ["ProjectMilestoneId"] = step.ProjectMilestoneId.ToString(),
                ["version"] = Field(page, "version"), ["ProgressUpdate"] = note, ["Status"] = "Completed" });
        }
        Check(await Submit("Initial artwork") == stepUrl, "Submitting work returns to its step");
        var review = await Page(customer, stepUrl);
        Check(review.Contains("Initial artwork") && !review.Contains("action=\"/Jobs/ApproveJobStep\""), "Review shows work and gates unpaid approval");
        var revision = new Dictionary<string, string> { ["ProjectMilestoneId"] = step.ProjectMilestoneId.ToString(),
            ["version"] = Field(review, "version"), ["Description"] = "Increase headline size" };
        await Post(customer, review, "/Jobs/RequestJobStepRevision", revision);
        Check((await Page(freelancer, stepUrl)).Contains("Customer revision feedback"), "Freelancer receives inline revision feedback");
        await Submit("Revised artwork");
        await Post(customer, review, "/Jobs/RequestJobStepRevision", revision);
        Check(await db.ProjectUpdates.CountAsync(u => u.ProjectMilestoneId == step.ProjectMilestoneId && u.Kind == ProjectUpdateKind.RevisionRequested) == 1,
            "Replaying the old review cannot request another revision");
        var workspace = "/Jobs/Workspace/" + id;
        var finalForm = await Page(freelancer, workspace);
        await Post(freelancer, finalForm, "/Jobs/SubmitProject", new() { ["jobRequestId"] = id, ["version"] = Field(finalForm, "version") });
        var paymentPage = "/Payments/Project/" + id;
        async Task<string> Checkout()
        {
            var page = await Page(customer, paymentPage);
            return await Post(customer, page, "/Payments/Checkout", new() { ["JobRequestId"] = id, ["ContractId"] = Field(page, "ContractId"),
                ["PaymentPlan"] = "FullProject", ["PaymentMethod"] = "OnlineBanking", ["TransactionReference"] = "TEST-REFERENCE" });
        }
        await AcceptBoth(await Checkout());
        await Checkout();
        var payment = await db.ProjectPayments.AsNoTracking().SingleAsync(p => p.JobRequestId == job.JobRequestId);
        await Post(admin, await Page(admin, "/Admin/Payments"), "/Admin/VerifyProjectPayment", new() { ["id"] = payment.ProjectPaymentId.ToString(), ["attemptNumber"] = payment.AttemptNumber.ToString() });
        review = await Page(customer, stepUrl);
        await Post(customer, review, "/Jobs/ApproveJobStep", new() { ["id"] = step.ProjectMilestoneId.ToString(), ["version"] = Field(review, "version") });
        Check(!await ProjectCompletion.IsCompleteAsync(db, job.JobRequestId), "Approval of a step alone cannot unlock reviews");
        var completion = await Page(customer, workspace);
        await Post(customer, completion, "/ProjectProgress/ApproveProject", new() { ["jobRequestId"] = id, ["submissionVersion"] = Field(completion, "submissionVersion") });
        Check(await ProjectCompletion.IsCompleteAsync(db, job.JobRequestId)
            && (await Page(customer, workspace)).Contains($"/Reviews/CreateProject?jobRequestId={id}")
            && !(await Page(freelancer, workspace)).Contains($"/Reviews/CreateProject?jobRequestId={id}"),
            "Verified payment and final approval unlock reviews for the client");
    }
}
