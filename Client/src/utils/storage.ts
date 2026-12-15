// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

/** Reads a value of this browser's storage; null when there is none or storage is blocked. */
export function readStored(key: string): string | null {
	try {
		return localStorage.getItem(key)
	} catch {
		return null
	}
}

/** Keeps a value in this browser's storage, or removes it with undefined; without storage nothing is kept. */
export function writeStored(key: string, value: string | undefined) {
	try {
		if (value === undefined) localStorage.removeItem(key)
		else localStorage.setItem(key, value)
	} catch {
		// Blocked storage: the value holds until the page is left.
	}
}
