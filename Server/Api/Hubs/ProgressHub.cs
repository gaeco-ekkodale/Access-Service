// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Services;
using Microsoft.AspNetCore.SignalR;

namespace Gaeco.Access.Api.Hubs;

/// <summary>
/// Tells the clients how far the service is behind the events it consumes and the rights it
/// publishes, so that they can show that guidelines or use cases are still arriving and that saved
/// rights are going out.
/// </summary>
/// <remarks>
/// Unauthenticated, like the graph hub of the instance service: a browser cannot put headers on a
/// web socket handshake, and the messages carry nothing but counts and the IDs of guidelines and
/// use cases, or of use cases and user groups. Names and content come from the authenticated API.
/// </remarks>
public class ProgressHub(ConsumptionProgress progress) : Hub
{
    /// <summary>Client method invoked with the <see cref="DTOs.ConsumptionProgressDTO"/> of every stream.</summary>
    public const string ProgressChangedEvent = "ProgressChanged";

    /// <summary>Sends the current state to a new client, which otherwise waits for the next change.</summary>
    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync(ProgressChangedEvent, progress.Snapshot());
        await base.OnConnectedAsync();
    }
}
