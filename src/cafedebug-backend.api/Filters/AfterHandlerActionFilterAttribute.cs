using cafedebug_backend.domain.Errors;
using cafedebug_backend.domain.Podcasts;
using cafedebug.backend.application.Common.DTOs.Response;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug_backend.domain.Shared;
using cafedebug_backend.domain.Shared.Errors;
using cafedebug.backend.application.Common.Validations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace cafedebug_backend.api.Filters;

public sealed class VersionConflictDetails : ProblemDetails
{
    public required string Code { get; init; }
    public long CurrentVersion { get; init; }
}

public sealed class GuestDuplicateDetails : ProblemDetails
{
    public required string Code { get; init; }
    public required IReadOnlyList<GuestProfileResponse> Candidates { get; init; }
}

public sealed class GuestUpdateConflictDetails : ProblemDetails
{
    public required string Code { get; init; }
    public long? CurrentVersion { get; init; }
    public IReadOnlyList<GuestProfileResponse>? Candidates { get; init; }
}

public sealed class GuestDeleteConflictDetails : ProblemDetails
{
    public required string Code { get; init; }
    public long? CurrentVersion { get; init; }
    public int? AppearanceCount { get; init; }
}

public class AfterHandlerActionFilterAttribute : ActionFilterAttribute
{
    private readonly IDictionary<ErrorType, Action<ActionExecutedContext, Result>> _failureHandlers;

    public AfterHandlerActionFilterAttribute()
    {
        _failureHandlers = new Dictionary<ErrorType, Action<ActionExecutedContext, Result>>
        {
            {ErrorType.ResourceUnauthorized, HandlerUnauthorized},
            {ErrorType.ValidationError, HandlerValidationError},
            {ErrorType.ResourceNotFound, HandlerNotFound},
            {ErrorType.ErrorWhenExecuting, HandlerError},
            {ErrorType.Forbidden, HandlerForbidden},
            {ErrorType.BadRequest, HandlerBadRequest}
        };
    }

    public override void OnActionExecuted(ActionExecutedContext context)
    {
        HandleResult(context);

        base.OnActionExecuted(context);
    }

    private void HandleResult(ActionExecutedContext context)
    {
        if (context.Result is not ObjectResult objectResult)
            return;

        if (objectResult.Value is not Result result)
            return;

        if (result.IsFailure)
        {
            HandleFailure(context, result);
        }
        else
        {
            var isGenericType = objectResult.Value.GetType().IsGenericType &&
                                objectResult.Value.GetType().GetGenericTypeDefinition() == typeof(Result<>);

            if (isGenericType)
            {
                dynamic dynamicResult = objectResult.Value;
                HandleGenericResult(context, dynamicResult);
            }
            else
            {
                context.Result = new NoContentResult();
            }
        }
    }

    private static void HandleGenericResult<TResult>(ActionExecutedContext context, Result<TResult> result)
    {
        context.Result = context.HttpContext.Request.Method == HttpMethod.Post.Method
            ? new CreatedResult(string.Empty, result.Value)
            : new OkObjectResult(result.Value);
    }

    private void HandleFailure(ActionExecutedContext context, Result result)
    {
        if (result.Error is GuestAssignmentError invalid)
        {
            context.Result = new BadRequestObjectResult(new ValidationErrorResponse
            {
                Code = invalid.Code, Message = invalid.Message, Errors = invalid.Fields
            });
            return;
        }

        if (result.Error is GuestHasAppearancesError inUse)
        {
            context.Result = new ConflictObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Guest has appearances",
                Detail = inUse.Message,
                Extensions = { ["code"] = inUse.Code, ["appearanceCount"] = inUse.AppearanceCount }
            });
            return;
        }

        if (result.Error is GuestDuplicateError duplicate)
        {
            context.Result = new ConflictObjectResult(new GuestDuplicateDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Possible duplicate guest",
                Detail = duplicate.Message,
                Code = duplicate.Code,
                Candidates = duplicate.Candidates.Select(g => g.ToProfileResponse()).ToArray()
            });
            return;
        }

        if (result.Error is VersionConflictError conflict)
        {
            context.Result = new ConflictObjectResult(new VersionConflictDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Version conflict",
                Detail = conflict.Message,
                Code = conflict.Code,
                CurrentVersion = conflict.CurrentVersion
            });
            return;
        }

        if (Enum.TryParse(result.Error.Code, out ErrorType errorType))
        {
            if (_failureHandlers.TryGetValue(errorType, out var handler))
            {
                handler.Invoke(context, result);
                return;
            }
        }

        context.Result = new BadRequestObjectResult(result.Error);
    }

    private static void HandlerValidationError(ActionExecutedContext context, Result result)
    {
        var details = result switch
        {
            IValidationResult validationResult => CreateValidationProblemDetails(result.Error, validationResult.Errors),
            _ => CreateValidationProblemDetails(result.Error)
        };

        context.Result = new BadRequestObjectResult(details);
    }

    private static void HandlerNotFound(ActionExecutedContext context, Result result)
    {
        var details = new ProblemDetails
        {
            Type = "https://tools.ietf.org/html/rfc7231#section-6.5.4",
            Title = "The specified resource was not found.",
            Detail = result.Error.Message
        };

        context.Result = new NotFoundObjectResult(details);
    }

    private static void HandlerUnauthorized(ActionExecutedContext context, Result result)
    {
        var details = new ProblemDetails
        {
            Status = StatusCodes.Status401Unauthorized,
            Title = "Unauthorized",
            Type = "https://tools.ietf.org/html/rfc7235#section-3.1",
            Detail = result.Error.Message
        };

        context.Result = new ObjectResult(details)
        {
            StatusCode = StatusCodes.Status401Unauthorized
        };
    }

    private static void HandlerForbidden(ActionExecutedContext context, Result result)
    {
        var details = new ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = "Forbidden",
            Type = "https://tools.ietf.org/html/rfc7231#section-6.5.3",
            Detail = result.Error.Message
        };

        context.Result = new ObjectResult(details)
        {
            StatusCode = StatusCodes.Status403Forbidden
        };
    }

    private static void HandlerBadRequest(ActionExecutedContext context, Result result)
    {
        var details = new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Bad Request",
            Type = "https://tools.ietf.org/html/rfc7231#section-6.5.1",
            Detail = result.Error.Message
        };

        context.Result = new BadRequestObjectResult(details);
    }
    
    private static void HandlerError(ActionExecutedContext context, Result result)
    {
        var details = new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "An error occurred while processing your request.",
            Type = "https://tools.ietf.org/html/rfc7231#section-6.6.1",
            Detail = result.Error.Message
        };

        context.Result = new ObjectResult(details)
        {
            StatusCode = StatusCodes.Status500InternalServerError
        };
    }

    private static ProblemDetails CreateValidationProblemDetails(Error error, Error[]? errors = null)
    {
        return new ProblemDetails
        {
            Title = "Validation Error",
            Type = "https://tools.ietf.org/html/rfc7231#section-6.5.1",
            Detail = error.Message,
            Status = StatusCodes.Status400BadRequest,
            Extensions = {{nameof(errors), errors}}
        };
    }
}
