// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

/** A copy of the set with the key added, or removed if it was in. */
export function toggled<T>(set: ReadonlySet<T>, key: T): Set<T> {
	const next = new Set(set)
	if (next.has(key)) next.delete(key)
	else next.add(key)
	return next
}

/** Sorts by name. */
export const byName = <T extends { name?: string | null }>(a: T, b: T) => (a.name ?? '').localeCompare(b.name ?? '')
