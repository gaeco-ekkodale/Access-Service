// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import Button from '@mui/material/Button'
import Dialog from '@mui/material/Dialog'
import DialogActions from '@mui/material/DialogActions'
import DialogContent from '@mui/material/DialogContent'
import DialogContentText from '@mui/material/DialogContentText'
import DialogTitle from '@mui/material/DialogTitle'

type UnsavedChangesDialogProps = {
	open: boolean
	changeCount: number
	/** What the user is about to do, e.g. "switch to another user group". */
	action: string
	isSaving: boolean
	onStay: () => void
	onDiscard: () => void
	onSave: () => void
}

/**
 * Asked before anything staged would be lost - when switching context and when leaving the page.
 *
 * Offering "Save and continue" matters here: the alternative is cancelling, saving by hand and
 * repeating the action, which is exactly the point at which people lose their changes instead.
 */
export default function UnsavedChangesDialog({
	open,
	changeCount,
	action,
	isSaving,
	onStay,
	onDiscard,
	onSave,
}: UnsavedChangesDialogProps) {
	return (
		<Dialog open={open} onClose={isSaving ? undefined : onStay} maxWidth='xs'>
			<DialogTitle>Unsaved changes</DialogTitle>
			<DialogContent>
				<DialogContentText>
					You have {changeCount} unsaved access-right change{changeCount === 1 ? '' : 's'}. They are
					lost if you {action} now.
				</DialogContentText>
			</DialogContent>
			<DialogActions sx={{ px: 3, pb: 2, gap: 1 }}>
				<Button onClick={onStay} disabled={isSaving}>
					Cancel
				</Button>
				<Button color='warning' onClick={onDiscard} disabled={isSaving}>
					Discard
				</Button>
				<Button variant='contained' onClick={onSave} disabled={isSaving}>
					{isSaving ? 'Saving…' : 'Save and continue'}
				</Button>
			</DialogActions>
		</Dialog>
	)
}
