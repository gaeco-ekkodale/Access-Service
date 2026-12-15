// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { HttpTransportType, HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import { useEffect, useRef } from 'react'

/** Server method carrying the progress of every event stream. */
const PROGRESS_CHANGED_EVENT = 'ProgressChanged'

/** How far the service is behind one stream of events it consumes, or with the rights it publishes. */
export type ConsumptionProgress = {
	/** The stream, e.g. `guidelines`. */
	source: string
	/** Events not applied yet; 0 when caught up. */
	pending: number
	/** For `rights`: classes sent since the publication was last through; for the projections: the read position they saved, which moves whenever they applied something. */
	applied: number
	/** For `rights`: the `useCaseId/userGroupId` being prepared, published or published last; null for the projections. */
	subjectId: string | null
	/** For `rights`: true while a publication keeps failing and is retried. */
	retrying: boolean
	/** True while the stream is rebuilt from its start because it no longer fits what the service applied. */
	rereading: boolean
	/** For `rights`: true while the Kafka transaction being sent is not committed yet. */
	batchOpen?: boolean
	/** For `rights`: the events of the open transaction sent so far. */
	batchEvents?: number
	/** For `rights`: true while the rules of the subject are expanded and compared with what was published, before anything is sent. */
	preparing?: boolean
}

/**
 * Follows the progress hub of a service: `onProgress` receives the state of every stream on
 * connecting and whenever it changed.
 *
 * The connection carries no token: the messages hold counts and IDs only, names come from the
 * authenticated API. Without the hub everything still works, the user only sees no progress.
 *
 * @param hubUrl - The full URL of the hub.
 * @param onProgress - Called with the state of every stream.
 */
export const useConsumptionProgress = (
	hubUrl: string,
	onProgress: (progress: ConsumptionProgress[]) => void,
) => {
	const onProgressRef = useRef(onProgress)

	useEffect(() => {
		onProgressRef.current = onProgress
	})

	useEffect(() => {
		let abandoned = false

		// Web sockets only and without credentials, like the graph hub of the InstanceService: the
		// service answers any origin with a wildcard, which a browser rejects with credentials.
		const connection = new HubConnectionBuilder()
			.withUrl(hubUrl, { withCredentials: false, transport: HttpTransportType.WebSockets })
			.configureLogging(LogLevel.Warning)
			.withAutomaticReconnect()
			.build()

		connection.on(PROGRESS_CHANGED_EVENT, (progress: ConsumptionProgress[]) =>
			onProgressRef.current(progress),
		)

		connection.start().catch(error => {
			// Stopping a connection that is still starting rejects the start.
			if (!abandoned) console.error('Consumption progress unavailable:', error)
		})

		return () => {
			abandoned = true
			connection
				.stop()
				.catch(error => console.error('Failed to close the progress connection:', error))
		}
	}, [hubUrl])
}
