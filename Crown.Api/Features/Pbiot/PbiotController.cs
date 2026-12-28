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
    public async Task<ActionResult<PbiotExamInfoResponse>> GetInfo(Guid? attemptId, CancellationToken cancellationToken)
    {
        var name = attemptId is { } id ? quiz.GetActiveCandidateName(id) : null;
        return new PbiotExamInfoResponse
        {
            Positions = [.. PbiotQuizService.Positions],
            DurationMinutes = await settings.GetPbiotDurationMinutesAsync(cancellationToken),
            MaxErrors = await settings.GetPbiotMaxErrorsAsync(cancellationToken),
            ActiveAttemptId = name is null ? null : attemptId,
            ActiveCandidateName = name
        };
    }

    [HttpPost("cancel")]
    public IActionResult Cancel([FromBody] PbiotCancelRequest request)
    {
        quiz.Cancel(request.AttemptId);
        return NoContent();
    }

    [HttpPost("start")]
    public async Task<ActionResult<PbiotStartResponse>> Start(
        [FromBody] PbiotStartRequest request,
        CancellationToken cancellationToken)
    {
        var duration = await settings.GetPbiotDurationMinutesAsync(cancellationToken);
        var maxErrors = await settings.GetPbiotMaxErrorsAsync(cancellationToken);
        try
        {
            return quiz.Start(request, duration, maxErrors);
        }
        catch (PbiotQuizException ex)
        {
            return BadRequest(ApiErrors.FromCode(ex.Code));
        }
    }

    [HttpGet("quiz")]
    public ActionResult<PbiotQuizResponse> GetQuiz(Guid attemptId)
    {
        try
        {
            return quiz.GetQuiz(attemptId);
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
            return quiz.Submit(request.AttemptId, request.Answers);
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
        if (!await IsProctorPasswordAsync(request.Password))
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

    /// <summary>Удаление записи журнала — тоже только по паролю проктора. Повторное удаление не ошибка.</summary>
    [HttpPost("journal/delete")]
    public async Task<IActionResult> DeleteJournalEntry([FromBody] PbiotJournalDeleteRequest request)
    {
        if (!await IsProctorPasswordAsync(request.Password))
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.PbiotJournalPasswordInvalid));
        }

        journal.Delete(request.Id);
        return NoContent();
    }

    [HttpGet("result")]
    public ActionResult<PbiotResultResponse> GetResult(Guid attemptId)
    {
        var result = quiz.GetResult(attemptId);
        if (result is null)
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.PbiotNotStarted));
        }

        return result;
    }

    // Проктор знает пароль учётки test, кандидат — нет.
    private async Task<bool> IsProctorPasswordAsync(string? password)
    {
        var user = await userManager.GetUserAsync(User);
        return user is not null && await userManager.CheckPasswordAsync(user, password ?? string.Empty);
    }
}
