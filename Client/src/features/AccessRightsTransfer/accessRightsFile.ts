// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { AccessRightsExportDTO, ApiError } from '../../api/AccessService'

/** The `format` marker the AccessService writes into every export. */
export const ACCESS_RIGHTS_FILE_FORMAT = 'gaeco.access-rights'

/**
 * The file name carries the source context so users can tell their exports apart. The file itself
 * does not: the UseCase and user group are chosen anew on import.
 */
export function buildExportFileName(useCaseName: string, userGroupName: string, date = new Date()) {
	const day = date.toISOString().slice(0, 10)
	return `access-rights_${toFileNamePart(useCaseName)}_${toFileNamePart(userGroupName)}_${day}.json`
}

function toFileNamePart(value: string) {
	return (
		value
			.trim()
			.replace(/[^\p{L}\p{N}._-]+/gu, '-')
			.replace(/^-+|-+$/g, '') || 'unnamed'
	)
}

export function downloadJson(content: unknown, fileName: string) {
	const blob = new Blob([JSON.stringify(content, null, 2)], { type: 'application/json' })
	const url = URL.createObjectURL(blob)
	const link = document.createElement('a')
	link.href = url
	link.download = fileName
	link.click()
	URL.revokeObjectURL(url)
}

export type ParsedAccessRightsFile =
	{ ok: true; file: AccessRightsExportDTO } | { ok: false; error: string }

/**
 * Catches the obvious mistakes - not JSON, not an export - before anything is sent. Everything
 * else (version, empty identifiers, duplicates) the server checks and explains.
 */
export async function parseAccessRightsFile(file: File): Promise<ParsedAccessRightsFile> {
	let content: unknown
	try {
		content = JSON.parse(await file.text())
	} catch {
		return { ok: false, error: 'The file is not valid JSON.' }
	}

	const candidate = content as Partial<AccessRightsExportDTO> | null
	if (candidate?.format !== ACCESS_RIGHTS_FILE_FORMAT || !(Array.isArray(candidate.rules) || Array.isArray(candidate.accessRights))) {
		return { ok: false, error: 'The file is not an access rights export.' }
	}

	return { ok: true, file: candidate as AccessRightsExportDTO }
}

/** How many entries a file holds: rules, or rights per property in a file of version 1. */
export const entriesOf = (file: AccessRightsExportDTO) => file.rules?.length ?? file.accessRights?.length ?? 0

/**
 * The message of a failed request: the validation errors of a 400, else what the server said, else
 * the fallback, e.g. "Saving failed", with the status.
 */
export function describeApiError(error: unknown, fallback: string): string {
	if (!(error instanceof ApiError)) {
		return `${fallback}.`
	}

	const body = error.body as
		{ errors?: Record<string, string[]>; message?: string } | string | undefined
	if (typeof body === 'string' && body) {
		return body
	}

	if (body && typeof body === 'object') {
		const messages = Object.values(body.errors ?? {}).flat()
		if (messages.length > 0) {
			return [...new Set(messages)].join(' ')
		}

		if (body.message) {
			return body.message
		}
	}

	return `${fallback} (${error.status}).`
}
