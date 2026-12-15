// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using FluentValidation.Results;

namespace Gaeco.Access.Api.Endpoints;

/// <summary>
/// Validation messages and the error response shape the API had as MVC controllers
/// (<c>[ApiController]</c> + data annotations), so clients see the same 400 bodies.
/// </summary>
public static class ValidationMessages
{
    /// <summary>The message MVC returned for a missing JSON body.</summary>
    public const string NonEmptyBodyRequired = "A non-empty request body is required.";

    /// <summary>The message of a failed <c>[Required]</c> attribute.</summary>
    public static string Required(string propertyName) => $"The {propertyName} field is required.";

    /// <summary>
    /// Builds an RFC 9110 validation problem details body like MVC's automatic 400 response:
    /// <c>{ type, title, status, errors: { field: [messages] }, traceId }</c>.
    /// </summary>
    public static object BuildValidationProblem(List<ValidationFailure> failures, HttpContext context, int statusCode)
    {
        var errors = failures
            .GroupBy(f => f.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(f => f.ErrorMessage).Distinct().ToArray());

        var problem = new HttpValidationProblemDetails(errors)
        {
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
            Title = "One or more validation errors occurred.",
            Status = statusCode,
        };
        problem.Extensions["traceId"] = System.Diagnostics.Activity.Current?.Id ?? context.TraceIdentifier;
        return problem;
    }
}
