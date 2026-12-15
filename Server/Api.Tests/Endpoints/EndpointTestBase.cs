// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FastEndpoints.Testing;

namespace Gaeco.Access.Api.Tests.Endpoints;

/// <summary>
/// The endpoint test classes share one in-memory app (and therefore its substitutes), so they must not run in parallel.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EndpointTestCollection
{
    public const string Name = "Endpoints";
}

/// <summary>
/// Base class of the endpoint tests: plain HTTP calls against the literal routes, so that the tests
/// pin the public contract (routes, verbs, status codes, JSON shape) rather than the endpoint classes.
/// </summary>
[Collection(EndpointTestCollection.Name)]
public abstract class EndpointTestBase : TestBase<AccessServiceApp>
{
    protected EndpointTestBase(AccessServiceApp app)
    {
        App = app;
        App.ResetSubstitutes();
        Client = app.CreateClient(c => c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(AccessServiceApp.AuthorizationHeader));
        Client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    protected AccessServiceApp App { get; }

    /// <summary>An authenticated client that accepts JSON, like the generated frontend client.</summary>
    protected HttpClient Client { get; }

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    protected static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    protected HttpRequestMessage Request(HttpMethod method, string url, string? json = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (json is not null)
        {
            request.Content = Json(json);
        }

        return request;
    }
}
