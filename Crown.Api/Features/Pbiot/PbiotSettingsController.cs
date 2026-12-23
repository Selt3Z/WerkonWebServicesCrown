using Crown.Contracts.Common;
using Crown.Contracts.Import;
using Crown.Contracts.Pbiot;
using Crown.Infrastructure.Api;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Import;
using Crown.Infrastructure.Pbiot;
using Crown.Infrastructure.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Crown.Features.Pbiot;

[ApiController]
[Route("api/settings/pbiot")]
[Authorize(Policy = AuthorizationPolicies.ManageUsers)]
public sealed class PbiotSettingsController(
    PbiotAccountService accounts,
    PbiotQuizService quiz,
    AppSettingsService settings,
    PbiotQuestionImportService import) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PbiotSettingsResponse>> Get(CancellationToken cancellationToken)
    {
        await accounts.EnsureAsync(cancellationToken);
        return await SettingsAsync(cancellationToken);
    }

    [HttpPut("password")]
    public async Task<ActionResult<PbiotSettingsResponse>> SetPassword(
        [FromBody] UpdatePbiotPasswordRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.PbiotPasswordRequired));
        }

        if (!string.Equals(request.Password, request.ConfirmPassword, StringComparison.Ordinal))
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.PbiotPasswordMismatch));
        }

        try
        {
            await accounts.SetPasswordAsync(request.Password, cancellationToken);
        }
        catch (PbiotPasswordException ex)
        {
            return BadRequest(ApiErrors.FromIdentityErrors(ex.Errors));
        }

        return await SettingsAsync(cancellationToken);
    }

    [HttpPut("duration")]
    public async Task<ActionResult<PbiotSettingsResponse>> SetDuration(
        [FromBody] UpdatePbiotDurationRequest request,
        CancellationToken cancellationToken)
    {
        if (request.DurationMinutes is not (>= AppSettingsDefaults.MinPbiotDurationMinutes
            and <= AppSettingsDefaults.MaxPbiotDurationMinutes))
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.PbiotDurationInvalid));
        }

        await settings.SetPbiotDurationMinutesAsync(request.DurationMinutes.Value, cancellationToken);
        return await SettingsAsync(cancellationToken);
    }

    [HttpPut("max-errors")]
    public async Task<ActionResult<PbiotSettingsResponse>> SetMaxErrors(
        [FromBody] UpdatePbiotMaxErrorsRequest request,
        CancellationToken cancellationToken)
    {
        if (request.MaxErrors is not (>= AppSettingsDefaults.MinPbiotMaxErrors
            and <= AppSettingsDefaults.MaxPbiotMaxErrors))
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.PbiotMaxErrorsInvalid));
        }

        await settings.SetPbiotMaxErrorsAsync(request.MaxErrors.Value, cancellationToken);
        return await SettingsAsync(cancellationToken);
    }

    [HttpPost("questions/preview")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(SpreadsheetImportFileHelper.MaxFileBytes + 1024 * 1024)]
    public async Task<ActionResult<SpreadsheetImportPreviewResponse>> PreviewQuestions(
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.SpreadsheetImportInvalidFile));
        }

        if (file.Length > SpreadsheetImportFileHelper.MaxFileBytes)
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.SpreadsheetImportFileTooLarge));
        }

        try
        {
            await using var stream = file.OpenReadStream();
            using var buffer = new MemoryStream((int)file.Length);
            await stream.CopyToAsync(buffer, cancellationToken);
            return Ok(import.Preview(buffer.ToArray(), file.FileName));
        }
        catch (SpreadsheetImportException ex)
        {
            return BadRequest(ApiErrors.FromCode(ex.Code));
        }
    }

    [HttpPost("questions/analyze")]
    [RequestSizeLimit(8 * 1024 * 1024)]
    public ActionResult<SpreadsheetImportAnalyzeResponse> AnalyzeQuestions(
        [FromBody] PbiotQuestionImportRequest request)
    {
        try
        {
            return import.Analyze(request);
        }
        catch (SpreadsheetImportException ex)
        {
            return BadRequest(ApiErrors.FromCode(ex.Code));
        }
    }

    [HttpPost("questions/commit")]
    [RequestSizeLimit(8 * 1024 * 1024)]
    public ActionResult<PbiotQuestionImportCommitResponse> CommitQuestions(
        [FromBody] PbiotQuestionImportRequest request)
    {
        try
        {
            return import.Commit(request);
        }
        catch (SpreadsheetImportException ex)
        {
            return BadRequest(ApiErrors.FromCode(ex.Code));
        }
        catch (PbiotQuizException ex)
        {
            return BadRequest(ApiErrors.FromCode(ex.Code));
        }
    }

    private async Task<PbiotSettingsResponse> SettingsAsync(CancellationToken cancellationToken) => new()
    {
        UserName = PbiotAccount.UserName,
        PasswordSet = await accounts.IsPasswordSetAsync(cancellationToken),
        QuestionCount = quiz.GetQuestionCount(),
        DurationMinutes = await settings.GetPbiotDurationMinutesAsync(cancellationToken),
        MaxErrors = await settings.GetPbiotMaxErrorsAsync(cancellationToken)
    };
}
