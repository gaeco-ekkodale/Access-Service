// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useEffect, useRef } from 'react'

type UnsavedChangesGuardOptions = {
	/** The guard only intervenes while there is something to lose. */
	enabled: boolean
	/**
	 * Called when a navigation was held back. Receives the continuation that performs it,
	 * so the caller can ask the user first and then either run or drop it.
	 */
	onBlocked: (proceed: () => void) => void
}

/**
 * Holds back navigation away from the module while changes are still unsaved.
 *
 * Two different exits have to be covered, and neither can be handled by the other's means:
 *
 * - Closing the tab, reloading or typing a new address is only reachable through
 *   `beforeunload`, where the browser shows its own wording and we cannot.
 * - Following a link is caught here instead, so the user gets the real dialog with the
 *   change count and a "save and continue" option.
 *
 * The link listener sits on `document` in the capture phase on purpose. This module runs as a
 * microfrontend inside a host whose navigation is outside our React tree, and a capture-phase
 * listener on the document runs before any framework handler further down - including the host's.
 * That makes the guard work for the host's own navigation bar, which is where people actually
 * click away from here.
 *
 * Navigation the host performs without a link (a button calling `navigate()`, for instance)
 * cannot be seen from inside the plugin and is therefore not covered.
 */
export default function useUnsavedChangesGuard({ enabled, onBlocked }: UnsavedChangesGuardOptions) {
	// Kept in a ref so a new callback identity does not re-register the listeners on every render.
	const onBlockedRef = useRef(onBlocked)
	onBlockedRef.current = onBlocked

	/**
	 * Set once the user has decided to leave anyway. Without it the browser's own unload prompt
	 * would appear on top of our dialog: the answer is already known, and React has not
	 * necessarily re-rendered with `enabled: false` by the time navigation starts.
	 */
	const isLeavingDeliberately = useRef(false)

	useEffect(() => {
		if (!enabled) {
			return
		}

		const handleBeforeUnload = (event: BeforeUnloadEvent) => {
			if (isLeavingDeliberately.current) {
				return
			}

			event.preventDefault()
			// Older browsers need returnValue set; the text itself is ignored everywhere.
			event.returnValue = ''
		}

		const handleClick = (event: MouseEvent) => {
			const isPlainLeftClick =
				event.button === 0 && !event.metaKey && !event.ctrlKey && !event.shiftKey && !event.altKey

			if (event.defaultPrevented || !isPlainLeftClick) {
				return
			}

			const anchor = (event.target as Element | null)?.closest?.('a[href]') as HTMLAnchorElement | null

			if (!anchor || anchor.hasAttribute('download')) {
				return
			}

			// Opening somewhere else leaves this page intact.
			if (anchor.target && anchor.target !== '_self') {
				return
			}

			let destination: URL
			try {
				destination = new URL(anchor.href, window.location.href)
			} catch {
				return
			}

			// mailto:, tel: and friends hand over to another application instead of navigating.
			if (destination.protocol !== 'http:' && destination.protocol !== 'https:') {
				return
			}

			const isSamePage =
				destination.origin === window.location.origin &&
				destination.pathname === window.location.pathname &&
				destination.search === window.location.search

			if (isSamePage) {
				return
			}

			event.preventDefault()
			event.stopPropagation()

			onBlockedRef.current(() => {
				isLeavingDeliberately.current = true
				// A full load is the only way to reach a route owned by the host rather than by
				// this plugin, now that the original click has been swallowed.
				window.location.assign(destination.href)
			})
		}

		window.addEventListener('beforeunload', handleBeforeUnload)
		document.addEventListener('click', handleClick, true)

		return () => {
			window.removeEventListener('beforeunload', handleBeforeUnload)
			document.removeEventListener('click', handleClick, true)
		}
	}, [enabled])
}
