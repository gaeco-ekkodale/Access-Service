// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useCallback, useState } from 'react'
import { readStored, writeStored } from '../utils/storage'

const read = (key: string) => {
	const value = Number(readStored(key))
	return Number.isFinite(value) && value > 0 ? value : undefined
}

/** A width the user chose, kept in this browser; undefined until one is chosen. */
export default function useStoredWidth(key: string) {
	const [width, setWidth] = useState<number | undefined>(() => read(key))

	const set = useCallback(
		(value: number | undefined) => {
			setWidth(value)
			writeStored(key, value === undefined ? undefined : String(Math.round(value)))
		},
		[key],
	)

	return [width, set] as const
}
