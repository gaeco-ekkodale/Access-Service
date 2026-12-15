// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useSyncExternalStore } from 'react'
import { ConsumptionProgress } from './useConsumptionProgress'

/**
 * The latest progress of every stream, from the one hub connection the snackbar holds, so that a page
 * can show it as well without connecting a second time; and the save the rights page runs, which the
 * snackbar shows until the hub reports its publication.
 */
let current = new Map<string, ConsumptionProgress>()
const listeners = new Set<() => void>()

const same = (a: ConsumptionProgress | undefined, b: ConsumptionProgress) =>
	!!a &&
	a.pending === b.pending &&
	a.applied === b.applied &&
	a.subjectId === b.subjectId &&
	a.retrying === b.retrying &&
	a.rereading === b.rereading &&
	a.batchOpen === b.batchOpen &&
	a.batchEvents === b.batchEvents &&
	a.preparing === b.preparing

/** Takes the latest progress; a stream whose fields did not change keeps its object, so its readers do not render again. */
export function publishProgress(streams: ConsumptionProgress[]) {
	const changed = streams.filter(stream => !same(current.get(stream.source), stream))
	if (changed.length === 0) return
	const next = new Map(current)
	changed.forEach(stream => next.set(stream.source, stream))
	current = next
	listeners.forEach(listener => listener())
}

const subscribe = (listener: () => void) => {
	listeners.add(listener)
	return () => {
		listeners.delete(listener)
	}
}

/** The latest progress of one stream, e.g. `guidelines`, or undefined before the hub has answered. */
export function useStreamProgress(source: string): ConsumptionProgress | undefined {
	return useSyncExternalStore(subscribe, () => current.get(source))
}

/** A save of the rights page: its request runs, or it just returned and the hub has not reported the publication yet. */
export type Saving = {
	/** What is saved, e.g. "Saving rights of Admin in Test". */
	title: string
	/** `saved` once the request returned with something saved, `failed` if nothing was. */
	state: 'running' | 'saved' | 'failed'
}

/**
 * How long a returned save stays in the snackbar unless the hub reports the publication sooner: two
 * of its broadcasts, so that the line goes on as the publication instead of closing in between.
 */
const HANDOFF_MS = 1000

let saving: Saving | undefined
let handoff: ReturnType<typeof setTimeout> | undefined
const savingListeners = new Set<() => void>()

const setSaving = (next: Saving | undefined) => {
	clearTimeout(handoff)
	handoff = undefined
	saving = next
	savingListeners.forEach(listener => listener())
}

/** The save request starts. */
export function startSaving(title: string) {
	setSaving({ title, state: 'running' })
}

/** The save request returned; a saved line stays a moment for the publication to take it over, a failed one shows its error. */
export function endSaving(saved: boolean) {
	if (!saving) return
	setSaving({ ...saving, state: saved ? 'saved' : 'failed' })
	handoff = setTimeout(() => setSaving(undefined), HANDOFF_MS)
}

/** The hub reports the publication: a saved line is taken over by it. */
export function handOverSaving() {
	if (saving?.state === 'saved') setSaving(undefined)
}

const subscribeSaving = (listener: () => void) => {
	savingListeners.add(listener)
	return () => {
		savingListeners.delete(listener)
	}
}

/** The save the rights page runs, if any. */
export function useSaving(): Saving | undefined {
	return useSyncExternalStore(subscribeSaving, () => saving)
}
