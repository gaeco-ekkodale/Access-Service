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
import ContentCopyIcon from '@mui/icons-material/ContentCopy'
import FileDownloadOutlinedIcon from '@mui/icons-material/FileDownloadOutlined'
import FileUploadOutlinedIcon from '@mui/icons-material/FileUploadOutlined'
import FormatListBulletedIcon from '@mui/icons-material/FormatListBulleted'
import KeyboardArrowDownIcon from '@mui/icons-material/KeyboardArrowDown'
import LockOutlinedIcon from '@mui/icons-material/LockOutlined'
import NoteOutlinedIcon from '@mui/icons-material/InsertDriveFileOutlined'
import Box from '@mui/material/Box'
import Button from '@mui/material/Button'
import Divider from '@mui/material/Divider'
import IconButton from '@mui/material/IconButton'
import ListItemIcon from '@mui/material/ListItemIcon'
import ListItemText from '@mui/material/ListItemText'
import Menu from '@mui/material/Menu'
import MenuItem from '@mui/material/MenuItem'
import TextField from '@mui/material/TextField'
import Tooltip from '@mui/material/Tooltip'
import Typography from '@mui/material/Typography'
import { ReactNode, useState } from 'react'
import { UseCaseDTO } from '../../api/AccessService'
import { plural } from '../../utils/format'
import { ink, tint } from './palette'

type UseCaseMenuProps = {
	useCases: UseCaseDTO[]
	selected?: UseCaseDTO
	onChange: (useCase: UseCaseDTO) => void
}

/** The use case the page shows, picked as in the other modules; the list names and describes them. */
function UseCaseMenu({ useCases, selected, onChange }: UseCaseMenuProps) {
	return (
		<TextField
			select
			size='small'
			value={selected?.id ?? ''}
			onChange={event => {
				const next = useCases.find(useCase => useCase.id === event.target.value)
				if (next) onChange(next)
			}}
			disabled={useCases.length === 0}
			slotProps={{
				htmlInput: { 'aria-label': 'Use case' },
				select: {
					displayEmpty: true,
					renderValue: value =>
						value ? (
							(useCases.find(useCase => useCase.id === value)?.name ?? String(value))
						) : (
							<Box component='span' sx={{ color: 'text.secondary', fontWeight: 400 }}>
								{useCases.length === 0 ? 'No use case yet' : 'Choose a use case'}
							</Box>
						),
				},
			}}
			sx={{
				width: 260,
				'& .MuiOutlinedInput-root': { height: 36, borderRadius: '8px', fontSize: 14, fontWeight: 600 },
			}}
		>
			{useCases.map(useCase => (
				<MenuItem key={useCase.id} value={useCase.id} sx={{ display: 'block', maxWidth: 420 }}>
					<Typography sx={{ fontSize: 14, fontWeight: 600 }} noWrap>
						{useCase.name}
					</Typography>
					{useCase.description ? (
						<Typography sx={{ fontSize: 12.5, color: 'text.secondary' }} noWrap>
							{useCase.description}
						</Typography>
					) : null}
				</MenuItem>
			))}
		</TextField>
	)
}

type RightsHeaderProps = UseCaseMenuProps & {
	isAdmin: boolean
	changeCount: number
	isSaving: boolean
	/** Copying, export and import need a use case and a group. */
	canAct: boolean
	/** Shown beside the actions, e.g. entries the projections could not confirm. */
	extra?: ReactNode
	onReview: () => void
	onDiscard: () => void
	onSave: () => void
	onCopy: () => void
	onExport: () => void
	onImport: () => void
}

/** The bar on top: the use case, copying, the rights files and, while something is not saved, the changes. */
export default function RightsHeader({
	useCases,
	selected,
	onChange,
	isAdmin,
	changeCount,
	isSaving,
	canAct,
	extra,
	onReview,
	onDiscard,
	onSave,
	onCopy,
	onExport,
	onImport,
}: RightsHeaderProps) {
	const [fileMenu, setFileMenu] = useState<HTMLElement | null>(null)

	return (
		<Box
			component='header'
			sx={{
				flex: 'none',
				display: 'flex',
				alignItems: 'center',
				gap: 1.5,
				height: 60,
				px: 2,
				bgcolor: 'background.paper',
				borderBottom: 1,
				borderColor: 'divider',
			}}
		>
			<Typography component='span' sx={{ fontSize: 18, fontWeight: 700, whiteSpace: 'nowrap' }}>
				Access Rights
			</Typography>
			<Divider orientation='vertical' flexItem sx={{ my: 2 }} />
			<UseCaseMenu useCases={useCases} selected={selected} onChange={onChange} />
			{!isAdmin ? (
				<Tooltip title='Changing rights needs the admin role'>
					<Box sx={{ display: 'flex', alignItems: 'center', gap: 0.75, fontSize: 14, fontWeight: 600, color: ink.body }}>
						<LockOutlinedIcon sx={{ fontSize: 17 }} />
						View only
					</Box>
				</Tooltip>
			) : null}
			<Box sx={{ flex: 1 }} />
			{extra}
			{isAdmin ? (
				<Tooltip title='Copy from group'>
					<span>
						<IconButton aria-label='Copy from group' disabled={!canAct || isSaving} onClick={onCopy} sx={{ width: 36, height: 36, color: ink.body, borderRadius: '8px' }}>
							<ContentCopyIcon sx={{ fontSize: 18 }} />
						</IconButton>
					</span>
				</Tooltip>
			) : null}
			<Tooltip title={isAdmin ? 'Export / import' : 'Export'}>
				<span>
					<IconButton
						aria-label={isAdmin ? 'Rights file: export or import' : 'Export the rights'}
						aria-haspopup={isAdmin ? 'menu' : undefined}
						disabled={!canAct}
						onClick={event => (isAdmin ? setFileMenu(event.currentTarget) : onExport())}
						sx={{ height: 36, px: 1, color: ink.body, borderRadius: '8px' }}
					>
						<NoteOutlinedIcon sx={{ fontSize: 18 }} />
						{isAdmin ? <KeyboardArrowDownIcon sx={{ fontSize: 15 }} /> : null}
					</IconButton>
				</span>
			</Tooltip>
			<Menu
				anchorEl={fileMenu}
				open={!!fileMenu}
				onClose={() => setFileMenu(null)}
				anchorOrigin={{ vertical: 'bottom', horizontal: 'right' }}
				transformOrigin={{ vertical: 'top', horizontal: 'right' }}
			>
				<MenuItem
					onClick={() => {
						setFileMenu(null)
						onExport()
					}}
				>
					<ListItemIcon>
						<FileDownloadOutlinedIcon fontSize='small' />
					</ListItemIcon>
					<ListItemText primary='Export' />
				</MenuItem>
				<MenuItem
					onClick={() => {
						setFileMenu(null)
						onImport()
					}}
				>
					<ListItemIcon>
						<FileUploadOutlinedIcon fontSize='small' />
					</ListItemIcon>
					<ListItemText primary='Import' />
				</MenuItem>
			</Menu>
			{isAdmin && changeCount > 0 ? (
				<>
					<Box sx={{ width: '1px', height: 28, bgcolor: ink.border, mx: 0.75 }} />
					<Box
						role='region'
						aria-label='Unsaved changes'
						sx={theme => ({ display: 'flex', alignItems: 'center', gap: 0.25, height: 44, px: 0.5, borderRadius: '10px', bgcolor: tint(theme) })}
					>
						<Button
							startIcon={<FormatListBulletedIcon sx={{ fontSize: 18 }} />}
							onClick={onReview}
							disabled={isSaving}
							sx={{ height: 36, px: 1.25, fontSize: 14, color: 'primary.main' }}
						>
							{plural(changeCount, 'change', 'changes')}
						</Button>
						<Tooltip title='Discard'>
							<span>
								<IconButton aria-label='Discard the changes' disabled={isSaving} onClick={onDiscard} sx={{ width: 34, height: 34, color: ink.body }}>
									<CloseIcon sx={{ fontSize: 18 }} />
								</IconButton>
							</span>
						</Tooltip>
						<Button variant='contained' disabled={isSaving} onClick={onSave} sx={{ height: 36, px: 2.25, fontSize: 14 }}>
							{isSaving ? 'Saving' : 'Save'}
						</Button>
					</Box>
				</>
			) : null}
		</Box>
	)
}
