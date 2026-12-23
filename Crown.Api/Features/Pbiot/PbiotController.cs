using Crown.Contracts.Common;
using Crown.Contracts.Pbiot;
using Crown.Infrastructure.Api;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Pbiot;
using Crown.Infrastructure.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Crown.Features.Pbiot;

[ApiController]
[Route("api/pbiot")]
[Authorize(Roles = AppRoles.Candidate)]
public sealed class PbiotController(
    PbiotQuizService quiz,
    PbiotJournal journal,
    AppSettingsService settings,
    UserManager<ApplicationUser> userManager) : ControllerBase
{
    [HttpGet("info")]
    public async Task<ActionResult<PbiotExamInfoResponse>> GetInfo(CancellationToken cancellationToken) =>
        new PbiotExamInfoResponse
        {
            Positions = [.. PbiotQuizService.Positions],
            DurationMinutes = await settings.GetPbiotDurationMinutesAsync(cancellationToken),
            MaxErrors = PbiotQuizService.MaxErrors
        };

    [HttpPost("start")]
    public async Task<ActionResult<PbiotStartResponse>> Start(
        [FromBody] PbiotStartRequest request,
        CancellationToken cancellationToken)
    {
        var duration = await settings.GetPbiotDurationMinutesAsync(cancellationToken);
        try
        {
            return quiz.Start(request, duration);
        }
        catch (PbiotQuizException ex)
        {
            return BadRequest(ApiErrors.FromCode(ex.Code));
        }
    }

    [HttpGet("quiz")]
    public ActionResult<PbiotQuizResponse> GetQuiz()
    {
        try
        {
            return quiz.GetQuiz();
        }
        catch (PbiotQuizException ex)
        {
            return BadRequest(ApiErrors.FromCode(ex.Code));
        }
    }

    [HttpPost("submit")]
    public ActionResult<PbiotResultResponse> Submit([FromBody] PbiotSubmitRequest request)
    {
        try
        {
            return quiz.Submit(request.Answers);
        }
        catch (PbiotQuizException ex)
        {
            return BadRequest(ApiErrors.FromCode(ex.Code));
        }
    }

    /// <summary>
    /// Кнопка журнала стоит на экране кандидата, поэтому каждый запрос подтверждается паролем:
    /// его знает только проктор.
    /// </summary>
    [HttpPost("journal")]
    public async Task<ActionResult<PbiotJournalResponse>> GetJournal([FromBody] PbiotJournalRequest request)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null || !await userManager.CheckPasswordAsync(user, request.Password ?? string.Empty))
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.PbiotJournalPasswordInvalid));
        }

        var items = journal.ReadAll();
        return new PbiotJournalResponse
        {
            Items = items,
            ExcelBase64 = Convert.ToBase64String(journal.BuildWorkbook(items))
        };
    }

    [HttpGet("result")]
    public ActionResult<PbiotResultResponse> GetResult()
    {
        var result = quiz.GetLastResult();
        if (result is null)
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.PbiotNotStarted));
        }

        return result;
    }
}
