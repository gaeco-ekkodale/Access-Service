// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import FileDownloadOutlinedIcon from '@mui/icons-material/FileDownloadOutlined'
import Alert from '@mui/material/Alert'
import Button from '@mui/material/Button'
import Dialog from '@mui/material/Dialog'
import DialogActions from '@mui/material/DialogActions'
import DialogContent from '@mui/material/DialogContent'
import DialogTitle from '@mui/material/DialogTitle'
import Typography from '@mui/material/Typography'
import { useMutation } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { AccessRightsService, UseCaseDTO, UserGroupDTO } from '../../api/AccessService'
import { plural } from '../../utils/format'
import { notify } from '../progress/progressBoard'
import { buildExportFileName, downloadJson } from './accessRightsFile'
import ItemSelect from './ItemSelect'

type ExportAccessRightsDialogProps = {
	open: boolean
	onClose: () => void
	useCase?: UseCaseDTO
	groups: UserGroupDTO[]
	/** The group chosen when the dialog opens. */
	initialGroupId?: string
	/** Groups with unsaved changes; the file holds what is saved. */
	changedGroupIds: Set<string>
}

/** Saves the rights of one group in the use case as a file, without the use case and the group. */
export default function ExportAccessRightsDialog({ open, onClose, useCase, groups, initialGroupId, changedGroupIds }: ExportAccessRightsDialogProps) {
	const [groupId, setGroupId] = useState('')

	useEffect(() => {
		if (open) setGroupId(initialGroupId || groups[0]?.id || '')
	}, [groups, initialGroupId, open])

	const group = groups.find(g => g.id === groupId)

	const { mutate: exportAccessRights, isPending } = useMutation({
		mutationFn: ({ useCase, group }: { useCase: UseCaseDTO; group: UserGroupDTO }) =>
			AccessRightsService.exportAccessRightsAsync(useCase.id, group.id),
		onSuccess: (file, { useCase, group }) => {
			const count = file.rules?.length ?? 0
			if (count === 0) {
				notify({ severity: 'info', title: `${group.name} has no rights in ${useCase.name} to export` })
				return
			}

			downloadJson(file, buildExportFileName(useCase.name ?? '', group.name))
			notify({ severity: 'success', title: `Exported ${plural(count, 'rule', 'rules')} of ${group.name}` })
			onClose()
		},
		onError: () => notify({ severity: 'error', title: 'Failed to export the rights' }),
	})

	const hasChanges = !!group && changedGroupIds.has(group.id)

	return (
		<Dialog open={open} onClose={isPending ? undefined : onClose} maxWidth='xs' fullWidth>
			<DialogTitle>Export the rights of a group</DialogTitle>
			<DialogContent>
				<div className='flex flex-col gap-3 pt-2'>
					<ItemSelect label='Group' items={groups} value={groupId} onChange={g => setGroupId(g.id)} />
					<Typography variant='caption' sx={{ color: 'text.secondary' }}>
						The file holds the saved rules of the group in {useCase?.name}, without use case and group, so it can
						be imported into any other.
					</Typography>
					{hasChanges ? (
						<Alert severity='warning' variant='outlined'>
							{group?.name} has unsaved changes. Save or discard them first; the file holds what is saved.
						</Alert>
					) : null}
				</div>
			</DialogContent>
			<DialogActions sx={{ px: 3, pb: 2, gap: 1 }}>
				<Button onClick={onClose} disabled={isPending}>
					Cancel
				</Button>
				<Button
					variant='contained'
					startIcon={<FileDownloadOutlinedIcon />}
					disabled={!useCase || !group || hasChanges || isPending}
					onClick={() => useCase && group && exportAccessRights({ useCase, group })}
				>
					{isPending ? 'Exporting' : 'Export'}
				</Button>
			</DialogActions>
		</Dialog>
	)
}
