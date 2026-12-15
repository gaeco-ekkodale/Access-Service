// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useCallback, useRef, useState } from 'react'

/**
 * The size of an element as laid out. Virtual lists need pixels, and the module sits in a host
 * layout whose height is not the window's, so the box itself is measured.
 */
export default function useElementSize<T extends HTMLElement>() {
	const [size, setSize] = useState({ width: 0, height: 0 })
	const observer = useRef<ResizeObserver | null>(null)

	const ref = useCallback((element: T | null) => {
		observer.current?.disconnect()
		observer.current = null
		if (!element) return

		observer.current = new ResizeObserver(entries => {
			const { width, height } = entries[0].contentRect
			setSize(current =>
				current.width === width && current.height === height ? current : { width, height },
			)
		})
		observer.current.observe(element)
	}, [])

	return [ref, size] as const
}
