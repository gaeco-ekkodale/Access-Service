// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Access.Api.DTOs;

/// <summary>
/// How far the service is behind one stream of events it consumes or publishes, as sent over the
/// progress hub.
/// </summary>
/// <param name="Source">
/// The stream: <c>guidelines</c> or <c>useCases</c> consumed, <c>rights</c> published (one event per
/// class of a use case and user group).
/// </param>
/// <param name="Pending">Events not applied (published) yet; 0 when caught up.</param>
/// <param name="Applied">
/// For <c>rights</c>: classes sent since the publication was last through. For <c>guidelines</c> and
/// <c>useCases</c>: the read position the projection saved, which moves whenever it applied something.
/// </param>
/// <param name="SubjectId">For <c>rights</c>: <c>useCaseId/userGroupId</c> of the pair being prepared, sent or sent last; otherwise <c>null</c>.</param>
/// <param name="Retrying">For <c>rights</c>: true while a pair waits after a failure.</param>
/// <param name="Rereading">
/// True while a projection reads its topic again from the start because the topic no longer fits
/// what the service applied (recreated, truncated, or no read position yet). Always false for <c>rights</c>.
/// </param>
/// <param name="BatchOpen">For <c>rights</c>: true while the Kafka transaction the publisher sends is not committed yet.</param>
/// <param name="BatchEvents">For <c>rights</c>: the events of the open transaction sent and acknowledged so far; 0 while none is open.</param>
/// <param name="Preparing">
/// For <c>rights</c>: true while the rules of the pair in <paramref name="SubjectId"/> are expanded into its
/// rows and compared with the topic, before anything of it is sent. With a whole guideline this takes a while.
/// </param>
public sealed record ConsumptionProgressDTO(
    string Source, long Pending, long Applied, string? SubjectId, bool Retrying, bool Rereading = false,
    bool BatchOpen = false, long BatchEvents = 0, bool Preparing = false);
