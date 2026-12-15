// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Security.Cryptography;

namespace Gaeco.Access.Api.Services.Publishing;

/// <summary>The hash the publication records per key: the SHA-256 of the message value, lower-case hex.</summary>
internal static class PublicationHash
{
    /// <summary>The hash of a message value.</summary>
    public static string Of(byte[] body) => Convert.ToHexStringLower(SHA256.HashData(body));
}

/// <summary>The broker acknowledged an offset the service's record of the topic does not allow.</summary>
internal sealed class TopicDivergedException(string topic, long acknowledged, long expected)
    : Exception($"the broker acknowledged offset {acknowledged} of {topic} where {expected} was next: the topic was recreated, lost messages or got others meanwhile");

/// <summary>A send or the commit failed and the transaction is aborted; what it left on the topic is read back.</summary>
internal sealed class TransactionAbortedException(Exception cause) : Exception("a transaction was aborted", cause);
