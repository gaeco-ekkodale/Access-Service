// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import FileUploadOutlinedIcon from '@mui/icons-material/FileUploadOutlined'
import Alert from '@mui/material/Alert'
import Button from '@mui/material/Button'
import Dialog from '@mui/material/Dialog'
import DialogActions from '@mui/material/DialogActions'
import DialogContent from '@mui/material/DialogContent'
import DialogTitle from '@mui/material/DialogTitle'
import FormControlLabel from '@mui/material/FormControlLabel'
import Radio from '@mui/material/Radio'
import RadioGroup from '@mui/material/RadioGroup'
import Typography from '@mui/material/Typography'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ChangeEvent, useEffect, useState } from 'react'
import {
	AccessRightsExportDTO,
	AccessRightsImportMode,
	AccessRightsService,
	UseCaseDTO,
	UserGroupDTO,
} from '../../api/AccessService'
import { plural } from '../../utils/format'
import { notify } from '../progress/progressBoard'
import { useUseCases, useUserGroups } from '../ProjectOverview/hooks'
import { RULES_KEY } from '../Rights/queries'
import { describeApiError, entriesOf, parseAccessRightsFile } from './accessRightsFile'
import ItemSelect from './ItemSelect'

type ImportAccessRightsDialogProps = {
	open: boolean
	onClose: () => void
	/** Preselected as the target; the user can import anywhere else. */
	currentUseCase?: UseCaseDTO
	currentUserGroup?: UserGroupDTO
	/** Whether a use case and group have unsaved changes, which an import into it would leave stale. */
	hasChanges: (useCaseId: string, groupId: string) => boolean
}

type SelectedFile = { name: string; content: AccessRightsExportDTO }

/**
 * Imports an exported file into a use case and group chosen here. The import is saved right away
 * on the server; it does not go through the unsaved changes.
 */
export default function ImportAccessRightsDialog({
	open,
	onClose,
	currentUseCase,
	currentUserGroup,
	hasChanges,
}: ImportAccessRightsDialogProps) {
	const queryClient = useQueryClient()
	// A failed refetch keeps the lists that were read.
	const { data: useCases } = useUseCases()
	const { data: userGroups } = useUserGroups()
	const [selectedFile, setSelectedFile] = useState<SelectedFile>()
	const [fileError, setFileError] = useState<string>()
	const [useCase, setUseCase] = useState<UseCaseDTO>()
	const [userGroup, setUserGroup] = useState<UserGroupDTO>()
	const [mode, setMode] = useState<AccessRightsImportMode>(AccessRightsImportMode.REPLACE)

	useEffect(() => {
		if (!open) {
			return
		}

		setSelectedFile(undefined)
		setFileError(undefined)
		setUseCase(currentUseCase)
		setUserGroup(currentUserGroup)
		setMode(AccessRightsImportMode.REPLACE)
	}, [currentUseCase, currentUserGroup, open])

	const { mutate: importAccessRights, isPending } = useMutation({
		mutationFn: ({
			useCaseId,
			userGroupId,
			content,
		}: {
			useCaseId: string
			userGroupId: string
			content: AccessRightsExportDTO
		}) => AccessRightsService.importAccessRightsAsync(useCaseId, userGroupId, mode, content),
		onSuccess: (result, { useCaseId, content }) => {
			queryClient.invalidateQueries({ queryKey: [RULES_KEY, useCaseId] })

			const what = content.rules ? 'rule' : 'right'
			notify({
				severity: 'success',
				title: `Imported ${plural(result.importedCount, what, `${what}s`)} into ${useCase?.name} / ${userGroup?.name}`,
				detail:
					result.skippedCount > 0
						? `${result.skippedCount} skipped because no guideline holds their class or property`
						: undefined,
			})
			onClose()
		},
		onError: error => notify({ severity: 'error', title: describeApiError(error, 'The import failed') }),
	})

	const handleFileChange = async (event: ChangeEvent<HTMLInputElement>) => {
		const file = event.target.files?.[0]
		// Lets the same file be picked again after fixing it.
		event.target.value = ''
		if (!file) {
			return
		}

		const parsed = await parseAccessRightsFile(file)
		if (!parsed.ok) {
			setSelectedFile(undefined)
			setFileError(parsed.error)
			return
		}

		setFileError(undefined)
		setSelectedFile({ name: file.name, content: parsed.file })
	}

	const isBlockedByDraft = !!useCase && !!userGroup && hasChanges(useCase.id, userGroup.id)
	const canImport = !!selectedFile && !!useCase && !!userGroup && !isBlockedByDraft && !isPending

	const handleImport = () => {
		if (!selectedFile || !useCase?.id || !userGroup?.id) {
			return
		}

		importAccessRights({
			useCaseId: useCase.id,
			userGroupId: userGroup.id,
			content: selectedFile.content,
		})
	}

	const entryCount = selectedFile ? entriesOf(selectedFile.content) : 0
	const entryName = selectedFile?.content.rules ? 'rule' : 'right'

	return (
		<Dialog open={open} onClose={isPending ? undefined : onClose} maxWidth='sm' fullWidth>
			<DialogTitle>Import a rights file</DialogTitle>
			<DialogContent>
				<div className='flex flex-col gap-4 pt-1'>
					<div className='flex flex-col gap-1'>
						<div>
							<Button variant='outlined' component='label' disabled={isPending} startIcon={<FileUploadOutlinedIcon />}>
								Choose a file
								<input
									type='file'
									accept='.json,application/json'
									hidden
									onChange={handleFileChange}
								/>
							</Button>
						</div>
						{selectedFile ? (
							<Typography variant='body2'>
								{selectedFile.name}: {plural(entryCount, entryName, `${entryName}s`)}
							</Typography>
						) : null}
						{fileError ? (
							<Alert severity='error' variant='outlined' sx={{ py: 0 }}>
								{fileError}
							</Alert>
						) : null}
					</div>

					<Typography variant='caption' sx={{ color: 'text.secondary' }}>
						The file holds no use case or group - choose where the rights go.
					</Typography>
					<ItemSelect label='Use case' items={useCases ?? []} value={useCase?.id ?? ''} onChange={setUseCase} />
					<ItemSelect label='Group' items={userGroups ?? []} value={userGroup?.id ?? ''} onChange={setUserGroup} />

					<RadioGroup
						value={mode}
						onChange={event => setMode(event.target.value as AccessRightsImportMode)}
					>
						<FormControlLabel
							value={AccessRightsImportMode.REPLACE}
							control={<Radio size='small' />}
							label='Replace - the file becomes the rules of the group in this use case'
						/>
						<FormControlLabel
							value={AccessRightsImportMode.MERGE}
							control={<Radio size='small' />}
							label='Merge - keep the other rules; where both have one, the file wins'
						/>
					</RadioGroup>

					{isBlockedByDraft ? (
						<Alert severity='warning' variant='outlined'>
							This group has unsaved changes in this use case. Save or discard them first.
						</Alert>
					) : null}
				</div>
			</DialogContent>
			<DialogActions sx={{ px: 3, pb: 2, gap: 1 }}>
				<Button onClick={onClose} disabled={isPending}>
					Cancel
				</Button>
				<Button variant='contained' onClick={handleImport} disabled={!canImport}>
					{isPending ? 'Importing' : 'Import'}
				</Button>
			</DialogActions>
		</Dialog>
	)
}
