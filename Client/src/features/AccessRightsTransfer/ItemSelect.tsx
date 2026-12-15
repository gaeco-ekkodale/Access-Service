// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import FormControl from '@mui/material/FormControl'
import InputLabel from '@mui/material/InputLabel'
import MenuItem from '@mui/material/MenuItem'
import Select from '@mui/material/Select'
import Typography from '@mui/material/Typography'
import { useId } from 'react'

type Item = { id: string; name: string; description?: string | null }

type ItemSelectProps<T extends Item> = {
	label: string
	items: T[]
	value: string
	onChange: (item: T) => void
}

/** Picks a use case or a group; a description shows as a second line in the list. Disabled while there is nothing to pick. */
export default function ItemSelect<T extends Item>({ label, items, value, onChange }: ItemSelectProps<T>) {
	const labelId = useId()
	return (
		<FormControl fullWidth size='small'>
			<InputLabel id={labelId}>{label}</InputLabel>
			<Select
				labelId={labelId}
				label={label}
				value={items.some(item => item.id === value) ? value : ''}
				disabled={items.length === 0}
				onChange={event => {
					const item = items.find(i => i.id === event.target.value)
					if (item) onChange(item)
				}}
				renderValue={id => items.find(item => item.id === id)?.name ?? id}
				MenuProps={{ slotProps: { paper: { sx: { maxWidth: 480 } } } }}
			>
				{items.map(item => (
					<MenuItem key={item.id} value={item.id} sx={{ display: 'block' }}>
						<Typography sx={{ fontSize: 14 }} noWrap>
							{item.name}
						</Typography>
						{item.description ? (
							<Typography sx={{ fontSize: 12.5, color: 'text.secondary' }} noWrap>
								{item.description}
							</Typography>
						) : null}
					</MenuItem>
				))}
			</Select>
		</FormControl>
	)
}
