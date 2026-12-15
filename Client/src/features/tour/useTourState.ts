// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useCallback, useEffect, useState } from 'react'
import { readStored, writeStored } from '../../utils/storage'

export type TourStatus = 'unseen' | 'completed' | 'skipped'

/**
 * Bump when the panels of a tour change substantially. Testers who already
 * dismissed the old version would otherwise never see the improved one.
 */
export const TOUR_VERSION = 8

const storageKeyFor = (tourKey: string) => `gaeco.tour.${tourKey}.v${TOUR_VERSION}`

const readStatus = (key: string): TourStatus => {
	const raw = readStored(key)
	return raw === 'completed' || raw === 'skipped' ? raw : 'unseen'
}

/**
 * Per-module tour state. Only the user's *choice* is persisted — never any
 * notion of progress through the platform, which is always derived from data.
 */
export const useTourState = (tourKey: string) => {
	const key = storageKeyFor(tourKey)
	const [status, setStatus] = useState<TourStatus>('completed')

	// Read after mount so a blocked localStorage cannot break the first render.
	useEffect(() => {
		setStatus(readStatus(key))
	}, [key])

	const persist = useCallback(
		(next: TourStatus) => {
			setStatus(next)
			writeStored(key, next)
		},
		[key]
	)

	return {
		status,
		markCompleted: useCallback(() => persist('completed'), [persist]),
		markSkipped: useCallback(() => persist('skipped'), [persist]),
	}
}
