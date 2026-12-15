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
import Button from '@mui/material/Button'
import Checkbox from '@mui/material/Checkbox'
import Dialog from '@mui/material/Dialog'
import FormControl from '@mui/material/FormControl'
import FormControlLabel from '@mui/material/FormControlLabel'
import MenuItem from '@mui/material/MenuItem'
import Select from '@mui/material/Select'
import { useEffect, useState } from 'react'
import { UserGroupDTO } from '../../api/AccessService'
import { toggled } from '../../utils/collections'
import { ink } from './palette'

type CopyRulesDialogProps = {
	open: boolean
	/** The groups to copy from: every group but the one copied to. */
	groups: UserGroupDTO[]
	guidelines: { id: string; name: string }[]
	onClose: () => void
	/** Stages the copy as unsaved changes. */
	onCopy: (fromGroupId: string, guidelineIds: string[]) => void
}

/** Copies the rules of another group, per guideline; the result is staged, not saved. */
export default function CopyRulesDialog({ open, groups, guidelines, onClose, onCopy }: CopyRulesDialogProps) {
	const [from, setFrom] = useState('')
	const [chosen, setChosen] = useState<Set<string>>(new Set())

	useEffect(() => {
		if (!open) return
		setFrom(current => (groups.some(g => g.id === current) ? current : groups[0]?.id ?? ''))
		setChosen(new Set(guidelines.map(g => g.id)))
	}, [groups, guidelines, open])

	return (
		<Dialog open={open} onClose={onClose} maxWidth='xs' fullWidth slotProps={{ paper: { sx: { borderRadius: '12px' } } }}>
			<Box sx={{ p: 2.5, display: 'flex', flexDirection: 'column', gap: 1.5 }}>
				<Box component='h2' sx={{ m: 0, fontSize: 16, fontWeight: 700, color: ink.text }}>
					Copy rights
				</Box>
				<Box>
					<Box component='label' id='copy-from-label' sx={{ display: 'block', fontSize: 13, fontWeight: 600, color: ink.body, mb: 0.75 }}>
						From
					</Box>
					<FormControl fullWidth size='small'>
						<Select labelId='copy-from-label' value={from} onChange={event => setFrom(event.target.value)} sx={{ fontSize: 14, fontWeight: 600 }}>
							{groups.map(group => (
								<MenuItem key={group.id} value={group.id}>
									{group.name}
								</MenuItem>
							))}
						</Select>
					</FormControl>
				</Box>
				<Box>
					<Box sx={{ fontSize: 13, fontWeight: 600, color: ink.body, mb: 0.25 }}>Guidelines</Box>
					{guidelines.map(guideline => (
						<FormControlLabel
							key={guideline.id}
							sx={{ display: 'flex', ml: -0.75, '& .MuiFormControlLabel-label': { fontSize: 14 } }}
							control={
								<Checkbox
									size='small'
									checked={chosen.has(guideline.id)}
									onChange={() => setChosen(current => toggled(current, guideline.id))}
								/>
							}
							label={guideline.name}
						/>
					))}
				</Box>
				<Box sx={{ display: 'flex', justifyContent: 'flex-end', gap: 1, mt: 0.5 }}>
					<Button onClick={onClose} sx={{ color: ink.body }}>
						Cancel
					</Button>
					<Button variant='contained' disabled={!from || chosen.size === 0} onClick={() => onCopy(from, [...chosen])}>
						Copy
					</Button>
				</Box>
			</Box>
		</Dialog>
	)
}
