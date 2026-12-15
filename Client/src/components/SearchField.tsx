// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import CloseIcon from '@mui/icons-material/Close'
import SearchIcon from '@mui/icons-material/Search'
import Box from '@mui/material/Box'
import IconButton from '@mui/material/IconButton'
import InputBase from '@mui/material/InputBase'
import type { SxProps, Theme } from '@mui/material/styles'
import { ElementType, ReactNode } from 'react'
import { ink } from '../features/Rights/palette'

type SearchFieldProps = {
	value: string
	onChange: (value: string) => void
	placeholder: string
	/** The name for screen readers. */
	label: string
	/** Shows a button that empties the field while it holds text. */
	clearLabel?: string
	icon?: ElementType
	size?: 'small' | 'medium'
	/** Framed in the primary, e.g. while a search is applied. */
	active?: boolean
	/** Shown before the clear button, e.g. the number of matches. */
	adornment?: ReactNode
	sx?: SxProps<Theme>
}

/** A framed text field with an icon, for finding or filtering a list. */
export default function SearchField({ value, onChange, placeholder, label, clearLabel, icon: Icon = SearchIcon, size = 'small', active = false, adornment, sx }: SearchFieldProps) {
	const medium = size === 'medium'
	return (
		<Box
			sx={[
				theme => ({
					display: 'flex',
					alignItems: 'center',
					gap: 1,
					height: medium ? 36 : 34,
					px: 1.25,
					border: `1px solid ${active ? theme.palette.primary.main : ink.field}`,
					borderRadius: '8px',
				}),
				...(Array.isArray(sx) ? sx : [sx]),
			]}
		>
			<Icon sx={{ fontSize: medium ? 18 : 17, color: ink.muted }} />
			<InputBase
				value={value}
				onChange={event => onChange(event.target.value)}
				placeholder={placeholder}
				slotProps={{ input: { 'aria-label': label } }}
				sx={{ flex: 1, fontSize: medium ? 14 : 13.5 }}
			/>
			{adornment}
			{clearLabel && value ? (
				<IconButton size='small' aria-label={clearLabel} onClick={() => onChange('')} sx={{ mr: -0.5 }}>
					<CloseIcon sx={{ fontSize: medium ? 16 : 15 }} />
				</IconButton>
			) : null}
		</Box>
	)
}
