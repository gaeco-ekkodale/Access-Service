// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { QueryClient, QueryKey, useQueryClient } from '@tanstack/react-query'
import { useMemo, useRef, useState } from 'react'
import { UseCaseDTO } from '../../api/AccessService/models/UseCaseDTO'
import { UserGroupDTO } from '../../api/AccessService/models/UserGroupDTO'
import ProgressSnackbar from '../progress/ProgressSnackbar'
import { formatCount, type ProgressActivity, type ProgressKind } from '../progress/progressBoard'
import {
	GUIDELINE_CLASSES_KEY,
	GUIDELINES_KEY,
	RULES_KEY,
	USE_CASES_KEY,
	USER_GROUPS_KEY,
} from '../Rights/queries'
import { handOverSaving, publishProgress, type Saving, useSaving } from './progressStore'
import { ConsumptionProgress, useConsumptionProgress } from './useConsumptionProgress'

type Source = {
	kind: ProgressKind
	/** What is being done, with the name of what it is done to if known. */
	busy: (subjectName?: string | null) => string
	/** What is being done while the stream is `preparing`. */
	preparing?: (subjectName?: string | null) => string
	/** Shown for a while once it is through. */
	done: string
	/** Shown instead of the title while it keeps failing; `<busy> is stuck` otherwise. */
	failed?: string
	/** True when applied counts what is done; otherwise it is a read position, and the snackbar counts from where the catch-up began. */
	counts?: boolean
	/** Queries showing what the stream brings, refetched once it is through. */
	refetch: QueryKey[]
	/** The name of what the stream works on, from the cached queries; the projections report none. */
	subjectName?: (queryClient: QueryClient, subjectId: string) => string | null | undefined
}

/** The streams of the service's own progress hub, in the order of the snackbar. */
const SOURCES: Record<string, Source> = {
	rights: {
		kind: 'send',
		busy: name => (name ? `Publishing rights of ${name}` : 'Publishing rights'),
		preparing: name => (name ? `Preparing rights of ${name}` : 'Preparing rights'),
		done: 'Rights published',
		failed: 'Publishing rights failed, trying again',
		counts: true,
		// Rules saved by another admin show once their rights are published.
		refetch: [[RULES_KEY]],
		// The subject is useCaseId/userGroupId.
		subjectName: (queryClient, id) => {
			const [useCaseId, groupId] = id.split('/')
			const group = queryClient
				.getQueryData<UserGroupDTO[]>([USER_GROUPS_KEY])
				?.find(g => g.id === groupId)?.name
			const useCase = queryClient
				.getQueryData<UseCaseDTO[]>([USE_CASES_KEY])
				?.find(u => u.id === useCaseId)?.name
			return group && useCase ? `${group} in ${useCase}` : null
		},
	},
	guidelines: {
		kind: 'consume',
		busy: () => 'Importing guidelines',
		done: 'Guidelines imported',
		// The rules carry whether their class or property is gone.
		refetch: [[GUIDELINES_KEY], [GUIDELINE_CLASSES_KEY], [RULES_KEY]],
	},
	useCases: {
		kind: 'consume',
		busy: () => 'Updating use cases',
		done: 'Use cases updated',
		refetch: [[USE_CASES_KEY]],
	},
}

const ORDER = Object.keys(SOURCES)

/** The stream of the rights publication, and the line of a save. */
const RIGHTS = 'rights'

const count = (value: number) => formatCount(value, 'en-US')

/** True while a stream has something to do or cannot go on. */
const isBusy = (progress: ConsumptionProgress) =>
	progress.pending > 0 ||
	Boolean(progress.batchOpen) ||
	Boolean(progress.preparing) ||
	Boolean(progress.rereading) ||
	progress.retrying

/** The line's detail for the rights: what a pair is prepared for, or a transaction that spans pairs. */
const detailOf = (progress: ConsumptionProgress, config: Source) => {
	if (!config.counts) return undefined
	if (progress.preparing) return 'Working out which classes changed'
	const events = progress.batchEvents ?? 0
	return progress.batchOpen && events > progress.applied
		? `${count(events)} events sent in this batch`
		: undefined
}

const activityOf = (
	progress: ConsumptionProgress,
	config: Source,
	name?: string | null,
): ProgressActivity => {
	const total = progress.applied + progress.pending
	const counted = !config.counts
		? { left: progress.pending, position: progress.applied }
		: progress.pending > 0
			? { done: progress.applied, total }
			: {}
	const title = progress.preparing && config.preparing ? config.preparing(name) : config.busy(name)
	if (progress.retrying)
		return {
			id: progress.source,
			kind: config.kind,
			title: config.failed ?? `${title} is stuck`,
			detail: config.failed ? undefined : detailOf(progress, config),
			error: true,
			...counted,
		}
	return {
		id: progress.source,
		kind: config.kind,
		title: progress.rereading ? `${title} again from the start` : title,
		detail: detailOf(progress, config),
		doneTitle: config.done,
		...counted,
	}
}

/**
 * A save of the rights page, under the line of the rights: their publication takes the line over
 * once the hub reports it. A save that failed stays as an error until dismissed.
 */
const savingActivity = (saving: Saving): ProgressActivity =>
	saving.state === 'failed'
		? { id: RIGHTS, kind: 'send', title: `${saving.title} failed`, detail: 'Nothing was saved', error: true }
		: { id: RIGHTS, kind: 'send', title: saving.title, doneTitle: 'Rights saved' }

/**
 * Shows in a snackbar what the AccessService works on, from its own progress hub: the rights it
 * prepares and publishes, transaction by transaction and pair by pair, and the guidelines and use
 * cases it takes over, with what is left and rebuilds; before that, a save of the rights page while
 * its request runs. Once a stream is through, the queries showing it are refetched, so new classes or
 * rules saved by another admin appear without a reload.
 */
const ConsumptionProgressSnackbar = () => {
	const queryClient = useQueryClient()
	const [published, setPublished] = useState<ProgressActivity[]>([])
	const seen = useRef(new Map<string, ConsumptionProgress>())
	const saving = useSaving()

	const refetch = (config: Source) => {
		for (const queryKey of config.refetch) queryClient.invalidateQueries({ queryKey })
	}

	useConsumptionProgress(
		`${import.meta.env.VITE_ACCESS_SERVICE_API_URL}/hubs/progress`,
		streams => {
			publishProgress(streams)

			const next: ProgressActivity[] = []
			for (const progress of [...streams].sort(
				(a, b) => ORDER.indexOf(a.source) - ORDER.indexOf(b.source),
			)) {
				const config = SOURCES[progress.source]
				if (!config) continue
				const previous = seen.current.get(progress.source)
				seen.current.set(progress.source, progress)

				if (isBusy(progress)) {
					if (progress.source === RIGHTS) handOverSaving()
					// Between the pairs of a batch the subject is the last pair, which is through.
					const name =
						progress.subjectId && (progress.pending > 0 || progress.preparing)
							? config.subjectName?.(queryClient, progress.subjectId)
							: null
					next.push(activityOf(progress, config, name))
					continue
				}

				// Through. A small batch between two messages shows only in a changed applied (a count
				// or a read position); on connecting there is nothing to compare with.
				if (
					previous &&
					(isBusy(previous) ||
						previous.applied !== progress.applied ||
						previous.subjectId !== progress.subjectId)
				)
					refetch(config)
			}

			setPublished(next)
		},
	)

	const activities = useMemo(
		() =>
			saving && !published.some(activity => activity.id === RIGHTS)
				? [savingActivity(saving), ...published]
				: published,
		[published, saving],
	)

	return <ProgressSnackbar activities={activities} locale='en-US' />
}

export default ConsumptionProgressSnackbar
