// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { User } from 'oidc-client-ts'
import { ApiError } from '../api/AccessService'
import type { ApiRequestOptions } from '../api/AccessService/core/ApiRequestOptions'

/**
 * The token of every request, read when the request is sent.
 *
 * The PluginHost renews the plugin's token after its own session; after the tab was idle or the
 * computer slept that happens a few seconds after the page is back, while the queries refetch at
 * once. A request whose token ran out or was answered with 401 therefore waits for the next one.
 */

/** How long a request waits for the PluginHost to hand over a new token. */
const RENEW_WAIT_MS = 30_000

let user: User | null | undefined
/** A token the service answered with 401; not sent again. */
let rejected: string | undefined
const waiting = new Set<() => void>()
/** The token each request went out with, so a 401 tells which token was rejected. */
const sentWith = new WeakMap<ApiRequestOptions, string | undefined>()

/** Takes the user of the plugin's auth context; called whenever it renders. */
export const setUser = (next: User | null | undefined) => {
	const changed = next?.access_token !== user?.access_token
	user = next
	if (!changed) return
	waiting.forEach(wake => wake())
	waiting.clear()
}

const isUsable = () => !!user?.access_token && user.access_token !== rejected && user.expired !== true

const nextToken = () =>
	new Promise<void>(resolve => {
		const wake = () => {
			clearTimeout(timer)
			waiting.delete(wake)
			resolve()
		}

		const timer = setTimeout(wake, RENEW_WAIT_MS)
		waiting.add(wake)
	})

/** The resolver for `OpenAPI.TOKEN`. */
export const accessToken = async (options: ApiRequestOptions): Promise<string> => {
	if (!isUsable()) await nextToken()
	const token = user?.access_token
	sentWith.set(options, token)
	return token ?? ''
}

/** Retries a request once when its token was rejected; the retry waits for the next token. */
export const retryAfterRenew = (failureCount: number, error: unknown): boolean => {
	if (failureCount > 0 || !(error instanceof ApiError) || error.status !== 401) return false
	rejected = sentWith.get(error.request)
	return true
}
