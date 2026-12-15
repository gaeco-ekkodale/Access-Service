// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import ReplayIcon from '@mui/icons-material/Replay'
import Box from '@mui/material/Box'
import ButtonBase from '@mui/material/ButtonBase'
import IconButton from '@mui/material/IconButton'
import Tooltip from '@mui/material/Tooltip'
import { PropertyRight } from '../../api/AccessService'
import { NEUTRAL_HOVER } from '../../styles/neutrals'
import { COLUMN_WIDTH, ink, pillSx, rightColours } from './palette'
import { RIGHTS, RIGHT_LABEL } from './rules'

type RightColumnsProps = {
	right: PropertyRight
	/** Set here (solid) or inherited (light). */
	isSet: boolean
	/** Where an inherited right comes from, shown on hover. */
	source?: string
	/** Whether the other two rights can be chosen. */
	editable: boolean
	/** E.g. "Wall" for the labels of screen readers. */
	label: string
	onSet?: (right: PropertyRight) => void
	width?: number
}

/**
 * The three fixed columns No access, Can view and Can edit: the current right sits in its column,
 * solid when set here and light when inherited; hovering the row shows the other two to choose.
 */
export default function RightColumns({ right, isSet, source, editable, label, onSet, width = COLUMN_WIDTH }: RightColumnsProps) {
	return (
		<Box role='group' aria-label={`${label}: ${RIGHT_LABEL[right]}`} sx={{ display: 'flex', flex: 'none', width: width * 3 }}>
			{RIGHTS.map(option => {
				const current = option === right
				if (!current && !editable)
					return <Box key={option} sx={{ width }} />

				const pill = (
					<ButtonBase
						// Read only: the current right as a plain label, not a disabled button.
						component={editable ? 'button' : 'span'}
						tabIndex={editable ? undefined : -1}
						disableRipple={!editable}
						aria-pressed={editable ? current : undefined}
						aria-label={`${label}: ${RIGHT_LABEL[option]}`}
						onClick={(event: React.MouseEvent) => {
							if (!editable) return
							event.stopPropagation()
							onSet?.(option)
						}}
						className={current ? undefined : 'right-choice'}
						sx={theme => ({
							...pillSx(theme, current ? (isSet ? 'set' : 'inherited') : 'choice'),
							cursor: editable ? 'pointer' : 'default',
							...(!current && {
								opacity: 0,
								'&:hover': { borderColor: 'primary.main', color: 'primary.main' },
								'&:focus-visible': { opacity: 1 },
							}),
						})}
					>
						{RIGHT_LABEL[option]}
					</ButtonBase>
				)

				return (
					<Box key={option} sx={{ width, display: 'flex', justifyContent: 'center' }}>
						{current && !isSet && source ? (
							<Tooltip title={source} placement='top' disableInteractive>
								<span>{pill}</span>
							</Tooltip>
						) : (
							pill
						)}
					</Box>
				)
			})}
		</Box>
	)
}

type InheritAgainProps = {
	visible: boolean
	label: string
	onClick: () => void
	title?: string
	/** Small sits in a column of 32 px beside the rights of a row; medium stands alone, e.g. in the class panel. */
	size?: 'small' | 'medium'
}

/** Removes the rule of a row, so that it inherits again. */
export function InheritAgain({ visible, label, onClick, title = 'Inherit again', size = 'small' }: InheritAgainProps) {
	const small = size === 'small'
	const button = visible ? (
		<Tooltip title={title} disableInteractive>
			<IconButton
				size={size}
				aria-label={`${label}: ${title.toLowerCase()}`}
				onClick={(event: React.MouseEvent) => {
					event.stopPropagation()
					onClick()
				}}
				sx={small ? { width: 28, height: 28, color: ink.muted } : { color: ink.muted }}
			>
				<ReplayIcon sx={{ fontSize: small ? 16 : 18 }} />
			</IconButton>
		</Tooltip>
	) : null

	return small ? <Box sx={{ width: 32, flex: 'none', display: 'flex', justifyContent: 'center' }}>{button}</Box> : button
}

/** A dot for unsaved changes. */
export function UnsavedDot({ title = 'Not saved yet' }: { title?: string }) {
	return (
		<Tooltip title={title} disableInteractive>
			<Box component='span' aria-label={title} sx={{ display: 'inline-block', width: 7, height: 7, borderRadius: '4px', bgcolor: 'primary.main', flex: 'none' }} />
		</Tooltip>
	)
}

/** A ring for rules further down: on the properties or the classes below. */
export function RulesRing({ title = 'Rules below' }: { title?: string }) {
	return (
		<Tooltip title={title} disableInteractive>
			<Box
				component='span'
				aria-label={title}
				sx={{ display: 'inline-block', width: 8, height: 8, borderRadius: '5px', border: '1.5px solid', borderColor: 'primary.main', flex: 'none', boxSizing: 'border-box' }}
			/>
		</Tooltip>
	)
}

type SegmentedRightProps = {
	right: PropertyRight
	isSet: boolean
	source?: string
	editable: boolean
	label: string
	onSet: (right: PropertyRight) => void
}

/** The right of the chosen class as one control of three segments. */
export function SegmentedRight({ right, isSet, source, editable, label, onSet }: SegmentedRightProps) {
	return (
		<Box
			role='group'
			aria-label={`${label}: ${RIGHT_LABEL[right]}`}
			sx={{ display: 'flex', height: 38, border: `1px solid ${ink.field}`, borderRadius: '8px', overflow: 'hidden', flex: 1 }}
		>
			{RIGHTS.map((option, i) => {
				const current = option === right
				const segment = (
					<ButtonBase
						disabled={!editable}
						aria-pressed={current}
						onClick={() => onSet(option)}
						sx={theme => ({
							flex: 1,
							height: '100%',
							fontSize: 13.5,
							fontWeight: current ? 600 : 500,
							borderLeft: i === 0 ? 'none' : `1px solid ${ink.field}`,
							...(current
								? rightColours(theme, isSet ? 'set' : 'inherited')
								: { bgcolor: 'background.paper', color: editable ? ink.body : ink.faint }),
							'&:hover': editable && !current ? { bgcolor: NEUTRAL_HOVER } : undefined,
						})}
					>
						{RIGHT_LABEL[option]}
					</ButtonBase>
				)
				return current && !isSet && source ? (
					<Tooltip key={option} title={source} disableInteractive>
						<Box sx={{ flex: 1, display: 'flex' }}>{segment}</Box>
					</Tooltip>
				) : (
					<Box key={option} sx={{ flex: 1, display: 'flex' }}>
						{segment}
					</Box>
				)
			})}
		</Box>
	)
}

/** The header of the three columns. */
export function ColumnHeads({ width = COLUMN_WIDTH }: { width?: number }) {
	return (
		<Box sx={{ display: 'flex', flex: 'none' }}>
			{RIGHTS.map(right => (
				<Box key={right} sx={{ width, textAlign: 'center', fontSize: 12, fontWeight: 600, color: ink.muted, whiteSpace: 'nowrap' }}>
					{RIGHT_LABEL[right]}
				</Box>
			))}
		</Box>
	)
}
