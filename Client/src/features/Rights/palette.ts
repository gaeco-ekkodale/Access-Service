// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { alpha, type Theme } from '@mui/material/styles'
import { NEUTRAL_BORDER } from '../../styles/neutrals'

/**
 * The neutral and signal colours of the page. The brand colour is the host's primary, taken from
 * the theme; these only grade text, lines and the levels around it.
 */
export const ink = {
	text: '#0E1B33',
	body: '#3D4757',
	muted: '#5B6576',
	faint: '#8A93A3',
	border: '#E3E7EE',
	field: NEUTRAL_BORDER,
	line: '#EEF1F6',
	head: '#FAFBFC',
}

/** The host's primary, lightly: the chosen row, an inherited right, the unsaved changes. */
export const tint = (theme: Theme) => alpha(theme.palette.primary.main, 0.08)

/** How a right is shown: set here, inherited, or offered as a choice. */
export type RightLook = 'set' | 'inherited' | 'choice'

/** The colours of a right set here (solid) or inherited (light). */
export const rightColours = (theme: Theme, look: Exclude<RightLook, 'choice'>) =>
	look === 'set' ? { bgcolor: 'primary.main', color: 'primary.contrastText' } : { bgcolor: tint(theme), color: 'primary.main' }

/** A right as a pill, as in the columns of the tree and the review. */
export const pillSx = (theme: Theme, look: RightLook) => ({
	height: 26,
	px: '10px',
	borderRadius: '13px',
	fontSize: 12.5,
	fontWeight: look === 'set' ? 600 : 500,
	whiteSpace: 'nowrap',
	border: '1px solid',
	...(look === 'choice'
		? { bgcolor: 'background.paper', borderColor: ink.field, color: ink.body }
		: { ...rightColours(theme, look), borderColor: look === 'set' ? 'primary.main' : 'transparent' }),
})

/** The width of one of the three columns in the tree. */
export const COLUMN_WIDTH = 84

/** Shows the other two rights while a row is hovered or focused; for the sx of the row. */
export const revealChoices = { '&:hover .right-choice, &:focus-within .right-choice': { opacity: 1 } }
