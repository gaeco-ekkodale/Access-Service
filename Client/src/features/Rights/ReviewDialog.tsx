// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import ArrowForwardIcon from '@mui/icons-material/ArrowForward'
import CloseIcon from '@mui/icons-material/Close'
import UndoIcon from '@mui/icons-material/Undo'
import Box from '@mui/material/Box'
import Button from '@mui/material/Button'
import Dialog from '@mui/material/Dialog'
import IconButton from '@mui/material/IconButton'
import Tooltip from '@mui/material/Tooltip'
import { PropertyRight } from '../../api/AccessService'
import { plural } from '../../utils/format'
import { ink, pillSx } from './palette'
import { RIGHT_LABEL } from './rules'

/** One staged change as the review lists it. */
export type ReviewLine = {
	groupId: string
	groupName: string
	key: string
	what: string
	/** The code of a class, or the class of a property. */
	context?: string
	from: PropertyRight
	to: PropertyRight
	/** The change removes a rule: the target inherits again. */
	inherits: boolean
}

type ReviewDialogProps = {
	open: boolean
	lines: ReviewLine[]
	isSaving: boolean
	onUndo: (line: ReviewLine) => void
	onDiscardAll: () => void
	onSave: () => void
	onClose: () => void
}

function Pill({ right, solid, inherited }: { right: PropertyRight; solid?: boolean; inherited?: boolean }) {
	return (
		<Box
			component='span'
			sx={theme => ({
				...pillSx(theme, solid ? (inherited ? 'inherited' : 'set') : 'choice'),
				display: 'inline-flex',
				alignItems: 'center',
				fontWeight: solid ? 600 : 500,
			})}
		>
			{RIGHT_LABEL[right]}
		</Box>
	)
}

/** The unsaved changes, per group: what, from, to; each can be undone. */
export default function ReviewDialog({ open, lines, isSaving, onUndo, onDiscardAll, onSave, onClose }: ReviewDialogProps) {
	const groups = [...new Set(lines.map(line => line.groupId))]

	return (
		<Dialog open={open} onClose={isSaving ? undefined : onClose} maxWidth='sm' fullWidth slotProps={{ paper: { sx: { borderRadius: '14px' } } }}>
			<Box sx={{ display: 'flex', alignItems: 'center', px: 3, py: 2.25, borderBottom: `1px solid ${ink.border}` }}>
				<Box component='h2' sx={{ m: 0, flex: 1, fontSize: 19, fontWeight: 700, color: ink.text }}>
					{plural(lines.length, 'change', 'changes')}
				</Box>
				<IconButton aria-label='Close' onClick={onClose} disabled={isSaving}>
					<CloseIcon fontSize='small' />
				</IconButton>
			</Box>
			<Box sx={{ px: 3, py: 1.5, maxHeight: '60vh', overflowY: 'auto' }}>
				{groups.map(groupId => (
					<Box key={groupId} component='section' aria-label={lines.find(line => line.groupId === groupId)?.groupName} sx={{ mb: 1.5 }}>
						<Box sx={{ fontSize: 13.5, fontWeight: 700, color: ink.body, py: 0.75, borderBottom: `1px solid ${ink.border}` }}>
							{lines.find(line => line.groupId === groupId)?.groupName}
						</Box>
						{lines
							.filter(line => line.groupId === groupId)
							.map(line => (
								<Box key={line.key} sx={{ display: 'flex', alignItems: 'center', gap: 1, minHeight: 44, borderBottom: `1px solid ${ink.line}` }}>
									<Box sx={{ flex: 1, minWidth: 0, fontSize: 13.5, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
										<Box component='span' sx={{ fontWeight: 600, color: ink.text }}>
											{line.what}
										</Box>{' '}
										{line.context ? (
											<Box component='span' sx={{ fontSize: 12.5, color: ink.muted }}>
												{line.context}
											</Box>
										) : null}
									</Box>
									<Pill right={line.from} />
									<ArrowForwardIcon sx={{ fontSize: 16, color: ink.muted }} />
									<Tooltip title={line.inherits ? 'Inherited' : ''} disableHoverListener={!line.inherits}>
										<span>
											<Pill right={line.to} solid inherited={line.inherits} />
										</span>
									</Tooltip>
									<Tooltip title='Undo'>
										<IconButton size='small' aria-label={`Undo ${line.what}`} onClick={() => onUndo(line)} disabled={isSaving} sx={{ ml: 1, color: ink.muted }}>
											<UndoIcon sx={{ fontSize: 17 }} />
										</IconButton>
									</Tooltip>
								</Box>
							))}
					</Box>
				))}
			</Box>
			<Box sx={{ display: 'flex', alignItems: 'center', px: 3, py: 1.75, borderTop: `1px solid ${ink.border}` }}>
				<Button onClick={onDiscardAll} disabled={isSaving} sx={{ color: ink.body, fontSize: 14 }}>
					Discard all
				</Button>
				<Box sx={{ flex: 1 }} />
				<Button variant='contained' onClick={onSave} disabled={isSaving || lines.length === 0} sx={{ height: 38, px: 2.75, fontSize: 14 }}>
					{isSaving ? 'Saving' : 'Save'}
				</Button>
			</Box>
		</Dialog>
	)
}
