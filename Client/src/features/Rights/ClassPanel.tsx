// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import ChecklistIcon from '@mui/icons-material/Checklist'
import ChevronRightIcon from '@mui/icons-material/ChevronRight'
import ExpandMoreIcon from '@mui/icons-material/ExpandMore'
import FilterListIcon from '@mui/icons-material/FilterList'
import ReplayIcon from '@mui/icons-material/Replay'
import SchemaOutlinedIcon from '@mui/icons-material/SchemaOutlined'
import Box from '@mui/material/Box'
import ButtonBase from '@mui/material/ButtonBase'
import CircularProgress from '@mui/material/CircularProgress'
import IconButton from '@mui/material/IconButton'
import ListItemIcon from '@mui/material/ListItemIcon'
import ListItemText from '@mui/material/ListItemText'
import Menu from '@mui/material/Menu'
import MenuItem from '@mui/material/MenuItem'
import Tooltip from '@mui/material/Tooltip'
import { memo, useEffect, useMemo, useState } from 'react'
import { ClassPropertyDTO, PropertyRight } from '../../api/AccessService'
import OverflowTooltip from '../../components/OverflowTooltip'
import SearchField from '../../components/SearchField'
import { NEUTRAL_HOVER } from '../../styles/neutrals'
import { toggled } from '../../utils/collections'
import { rememberProperty } from './names'
import { ink, revealChoices } from './palette'
import { useClassProperties } from './queries'
import RightColumns, { ColumnHeads, RulesRing, InheritAgain, SegmentedRight, UnsavedDot } from './RightColumns'
import { ClassTree, RIGHTS, RIGHT_LABEL, Resolution, Target, ancestors, propertyRight, sourceLabel, targetKey } from './rules'

/** The width of a right column in the panel. */
const PANEL_COLUMN = 80

type ClassPanelProps = {
	guidelineName: string
	tree?: ClassTree
	resolution?: Resolution
	classId?: string
	editable: boolean
	stagedKeys: ReadonlySet<string>
	onSelectClass: (classId: string) => void
	onSet: (targets: Target[], right: PropertyRight | null) => void
}

type PropertySet = { key: string; name: string; properties: ClassPropertyDTO[]; ruled: number }

/**
 * The chosen class: its right, and its properties grouped by property set, each with the right the
 * group has on it. Set ones first; a set heading sets every property of the set.
 */
export default memo(function ClassPanel({ guidelineName, tree, resolution, classId, editable, stagedKeys, onSelectClass, onSet }: ClassPanelProps) {
	const node = classId ? tree?.byId.get(classId) : undefined
	const guidelineId = tree?.guidelineId
	const properties = useClassProperties(guidelineId, node ? classId : undefined)
	const [filter, setFilter] = useState('')
	const [collapsed, setCollapsed] = useState<Set<string>>(new Set())

	useEffect(() => {
		setFilter('')
		setCollapsed(new Set())
	}, [classId])

	useEffect(() => {
		if (guidelineId && classId) properties.data?.forEach(p => rememberProperty(guidelineId, classId, p.id, p.name))
	}, [classId, guidelineId, properties.data])

	const sets = useMemo<PropertySet[]>(() => {
		if (!properties.data || !classId || !resolution) return []
		const wanted = filter.trim().toLowerCase()
		const rules = resolution.properties.get(classId)
		const bySet = new Map<string, PropertySet>()
		for (const property of properties.data) {
			if (wanted && !property.name.toLowerCase().includes(wanted) && !(property.code ?? '').toLowerCase().includes(wanted)) continue
			const key = property.propertySetId ?? ''
			const set = bySet.get(key) ?? { key, name: property.propertySetName ?? 'Other properties', properties: [], ruled: 0 }
			set.properties.push(property)
			if (rules?.has(property.id)) set.ruled++
			bySet.set(key, set)
		}

		const hasRule = (p: ClassPropertyDTO) => (rules?.has(p.id) ? 0 : 1)
		return [...bySet.values()]
			.map(set => ({ ...set, properties: [...set.properties].sort((a, b) => hasRule(a) - hasRule(b)) }))
			.sort((a, b) => (b.ruled > 0 ? 1 : 0) - (a.ruled > 0 ? 1 : 0) || (a.key === '' ? 1 : 0) - (b.key === '' ? 1 : 0) || a.name.localeCompare(b.name))
	}, [classId, filter, properties.data, resolution])

	if (!node || !tree || !resolution || !classId) {
		return (
			<Box sx={{ height: '100%', display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', gap: 1, color: ink.muted }}>
				<SchemaOutlinedIcon sx={{ fontSize: 28, color: ink.faint }} />
				<Box sx={{ fontSize: 14 }}>Pick a class</Box>
			</Box>
		)
	}

	const resolved = resolution.classes.get(classId)!
	const path = ancestors(tree, classId)
	const parent = path[path.length - 1]
	const source = sourceLabel(resolved, tree, guidelineName)
	const classKey = targetKey({ guidelineId: tree.guidelineId, classId })

	return (
		<Box sx={{ height: '100%', display: 'flex', flexDirection: 'column', minHeight: 0 }}>
			<Box sx={{ px: 2.25, pt: 2, pb: 2, borderBottom: `1px solid ${ink.border}` }}>
				<Box component='nav' aria-label='Path' sx={{ fontSize: 12.5, color: ink.muted, display: 'flex', gap: 0.5, alignItems: 'center', whiteSpace: 'nowrap', overflow: 'hidden' }}>
					<span>{guidelineName}</span>
					{path.length > 1 ? <span>› …</span> : null}
					{parent ? (
						<>
							<span>›</span>
							<ButtonBase onClick={() => onSelectClass(parent)} sx={{ fontSize: 12.5, color: 'primary.main', textDecoration: 'underline' }}>
								{tree.byId.get(parent)?.name}
							</ButtonBase>
						</>
					) : null}
				</Box>
				<Box sx={{ display: 'flex', alignItems: 'baseline', gap: 1, mt: 0.5 }}>
					<Box component='h2' sx={{ m: 0, fontSize: 19, fontWeight: 700, color: ink.text }}>
						{node.name}
					</Box>
					{node.code && node.code !== node.name ? <Box sx={{ fontSize: 13, color: ink.muted }}>{node.code}</Box> : null}
					{stagedKeys.has(classKey) ? <UnsavedDot /> : null}
				</Box>
				<Box sx={{ display: 'flex', alignItems: 'center', gap: 0.5, mt: 1.5 }}>
					<SegmentedRight
						right={resolved.right}
						isSet={resolved.isSet}
						source={source}
						editable={editable}
						label={node.name}
						onSet={right => onSet([{ guidelineId: tree.guidelineId, classId }], right)}
					/>
					<InheritAgain
						visible={editable && resolved.isSet}
						label={node.name}
						size='medium'
						onClick={() => onSet([{ guidelineId: tree.guidelineId, classId }], null)}
					/>
				</Box>
			</Box>

			<Box sx={{ display: 'flex', alignItems: 'center', gap: 1.5, px: 2.25, py: 1.25 }}>
				<Box sx={{ fontSize: 14.5, fontWeight: 700, color: ink.text }}>Properties</Box>
				<SearchField
					value={filter}
					onChange={setFilter}
					placeholder='Filter'
					label='Filter the properties'
					clearLabel='Clear the filter'
					icon={FilterListIcon}
					sx={{ flex: 1 }}
				/>
			</Box>
			<Box sx={{ display: 'flex', alignItems: 'center', height: 28, pr: 1.5, borderBottom: `1px solid ${ink.border}` }}>
				<Box sx={{ flex: 1 }} />
				<ColumnHeads width={PANEL_COLUMN} />
				<Box sx={{ width: 32 }} />
			</Box>

			<Box sx={{ flex: 1, minHeight: 0, overflowY: 'auto' }}>
				{properties.isPending ? (
					<Box sx={{ display: 'flex', justifyContent: 'center', py: 4 }}>
						<CircularProgress size={22} />
					</Box>
				) : sets.length === 0 ? (
					<Box sx={{ px: 2.25, py: 3, fontSize: 13.5, color: ink.muted }}>{filter ? 'No property matches' : 'No properties'}</Box>
				) : (
					sets.map(set => (
						<PropertySetGroup
							key={set.key}
							set={set}
							open={!collapsed.has(set.key)}
							onToggle={() => setCollapsed(current => toggled(current, set.key))}
							tree={tree}
							classId={classId}
							resolution={resolution}
							editable={editable}
							stagedKeys={stagedKeys}
							onSet={onSet}
						/>
					))
				)}
			</Box>
		</Box>
	)
})

type PropertySetGroupProps = {
	set: PropertySet
	open: boolean
	onToggle: () => void
	tree: ClassTree
	classId: string
	resolution: Resolution
	editable: boolean
	stagedKeys: ReadonlySet<string>
	onSet: (targets: Target[], right: PropertyRight | null) => void
}

function PropertySetGroup({ set, open, onToggle, tree, classId, resolution, editable, stagedKeys, onSet }: PropertySetGroupProps) {
	const [menu, setMenu] = useState<HTMLElement | null>(null)
	const targets = set.properties.map(p => ({ guidelineId: tree.guidelineId, classId, propertyId: p.id }))
	const className = tree.byId.get(classId)?.name ?? classId

	return (
		<Box component='section' aria-label={set.name}>
			<Box
				sx={{ display: 'flex', alignItems: 'center', height: 38, pl: 1, pr: 1.5, borderBottom: `1px solid ${ink.line}`, bgcolor: ink.head, cursor: 'pointer' }}
				onClick={onToggle}
			>
				<IconButton size='small' aria-label={open ? `Collapse ${set.name}` : `Expand ${set.name}`} sx={{ width: 26, height: 26 }}>
					{open ? <ExpandMoreIcon sx={{ fontSize: 18 }} /> : <ChevronRightIcon sx={{ fontSize: 18 }} />}
				</IconButton>
				<OverflowTooltip title={set.name} sx={{ fontSize: 13.5, fontWeight: 700, color: ink.text, ml: 0.5 }} />
				{set.ruled > 0 ? (
					<Box sx={{ ml: 1 }}>
						<RulesRing title='Rules in this set' />
					</Box>
				) : null}
				<Box sx={{ flex: 1 }} />
				{editable ? (
					<>
						<Tooltip title='Set all'>
							<IconButton
								size='small'
								aria-label={`Set all of ${set.name}`}
								aria-haspopup='menu'
								onClick={event => {
									event.stopPropagation()
									setMenu(event.currentTarget)
								}}
								sx={{ color: ink.body }}
							>
								<ChecklistIcon sx={{ fontSize: 18 }} />
								<ExpandMoreIcon sx={{ fontSize: 14, ml: -0.25 }} />
							</IconButton>
						</Tooltip>
						<Menu anchorEl={menu} open={!!menu} onClose={() => setMenu(null)} onClick={event => event.stopPropagation()}>
							{RIGHTS.map(right => (
								<MenuItem
									key={right}
									onClick={() => {
										setMenu(null)
										onSet(targets, right)
									}}
								>
									<ListItemText primary={RIGHT_LABEL[right]} />
								</MenuItem>
							))}
							<MenuItem
								disabled={set.ruled === 0}
								onClick={() => {
									setMenu(null)
									onSet(targets, null)
								}}
							>
								<ListItemIcon>
									<ReplayIcon fontSize='small' />
								</ListItemIcon>
								<ListItemText primary='Inherit again' />
							</MenuItem>
						</Menu>
					</>
				) : null}
			</Box>
			{open
				? set.properties.map(property => {
						const key = targetKey({ guidelineId: tree.guidelineId, classId, propertyId: property.id })
						const { right, isSet } = propertyRight(resolution, classId, property.id)
						return (
							<Box
								key={property.id}
								sx={{ display: 'flex', alignItems: 'center', height: 35, pl: 4.25, pr: 1.5, borderBottom: `1px solid ${ink.line}`, '&:hover': { bgcolor: NEUTRAL_HOVER }, ...revealChoices }}
							>
								<Box sx={{ flex: 1, minWidth: 0, display: 'flex', alignItems: 'center', gap: 0.75 }}>
									<OverflowTooltip title={property.name} sx={{ fontSize: 13.5, color: ink.text }} />
									{stagedKeys.has(key) ? <UnsavedDot /> : null}
								</Box>
								<RightColumns
									right={right}
									isSet={isSet}
									source={isSet ? undefined : `From ${className}`}
									editable={editable}
									label={property.name}
									width={PANEL_COLUMN}
									onSet={value => onSet([{ guidelineId: tree.guidelineId, classId, propertyId: property.id }], value)}
								/>
								<InheritAgain
									visible={editable && isSet}
									label={property.name}
									onClick={() => onSet([{ guidelineId: tree.guidelineId, classId, propertyId: property.id }], null)}
								/>
							</Box>
						)
					})
				: null}
		</Box>
	)
}
