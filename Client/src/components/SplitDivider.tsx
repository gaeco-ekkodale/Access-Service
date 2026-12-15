// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import Box from '@mui/material/Box'
import { KeyboardEvent, PointerEvent, useRef } from 'react'

/** How far an arrow key moves the divider, and with Shift. */
const STEP = 16
const BIG_STEP = 64

type SplitDividerProps = {
	/** The width of the pane right of the divider. */
	width: number
	min: number
	max: number
	label: string
	onChange: (width: number) => void
	/** Back to the width the page starts with. */
	onReset: () => void
}

/**
 * The divider between two panes, dragged to change the width of the right one. Arrow keys move it,
 * Home and End go to the limits, a double click resets it.
 */
export default function SplitDivider({ width, min, max, label, onChange, onReset }: SplitDividerProps) {
	const start = useRef<{ x: number; width: number } | null>(null)
	const clamp = (value: number) => Math.min(max, Math.max(min, value))

	const onPointerDown = (event: PointerEvent<HTMLDivElement>) => {
		event.currentTarget.setPointerCapture(event.pointerId)
		start.current = { x: event.clientX, width }
	}

	const onPointerMove = (event: PointerEvent<HTMLDivElement>) => {
		if (!start.current) return
		onChange(clamp(start.current.width + start.current.x - event.clientX))
	}

	const onPointerUp = (event: PointerEvent<HTMLDivElement>) => {
		start.current = null
		event.currentTarget.releasePointerCapture(event.pointerId)
	}

	const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
		const step = event.shiftKey ? BIG_STEP : STEP
		const next =
			event.key === 'ArrowLeft' ? width + step
			: event.key === 'ArrowRight' ? width - step
			: event.key === 'Home' ? max
			: event.key === 'End' ? min
			: undefined
		if (next === undefined) return
		event.preventDefault()
		onChange(clamp(next))
	}

	return (
		<Box
			role='separator'
			aria-orientation='vertical'
			aria-label={label}
			aria-valuenow={Math.round(width)}
			aria-valuemin={Math.round(min)}
			aria-valuemax={Math.round(max)}
			tabIndex={0}
			onPointerDown={onPointerDown}
			onPointerMove={onPointerMove}
			onPointerUp={onPointerUp}
			onPointerCancel={onPointerUp}
			onDoubleClick={onReset}
			onKeyDown={onKeyDown}
			sx={{
				width: 12,
				cursor: 'col-resize',
				touchAction: 'none',
				display: 'flex',
				justifyContent: 'center',
				outline: 'none',
				'&::after': { content: '""', width: 2, borderRadius: 1, bgcolor: 'transparent', transition: 'background-color 120ms' },
				'&:hover::after, &:focus-visible::after, &:active::after': { bgcolor: 'primary.main' },
			}}
		/>
	)
}
