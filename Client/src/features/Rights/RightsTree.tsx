// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import ChevronRightIcon from '@mui/icons-material/ChevronRight'
import ContentCopyIcon from '@mui/icons-material/ContentCopy'
import DeleteSweepOutlinedIcon from '@mui/icons-material/DeleteSweepOutlined'
import ExpandMoreIcon from '@mui/icons-material/ExpandMore'
import UnfoldLessIcon from '@mui/icons-material/UnfoldLess'
import UnfoldMoreIcon from '@mui/icons-material/UnfoldMore'
import VisibilityOutlinedIcon from '@mui/icons-material/VisibilityOutlined'
import Box from '@mui/material/Box'
import Button from '@mui/material/Button'
import ButtonBase from '@mui/material/ButtonBase'
import Checkbox from '@mui/material/Checkbox'
import CircularProgress from '@mui/material/CircularProgress'
import IconButton from '@mui/material/IconButton'
import Tooltip from '@mui/material/Tooltip'
import { CSSProperties, ReactNode, memo, useCallback, useEffect, useMemo, useState } from 'react'
import { List, RowComponentProps, useListRef } from 'react-window'
import { PropertyRight } from '../../api/AccessService'
import OverflowTooltip from '../../components/OverflowTooltip'
import SearchField from '../../components/SearchField'
import useElementSize from '../../hooks/useElementSize'
import useSettled from '../../hooks/useSettled'
import { NEUTRAL_HOVER } from '../../styles/neutrals'
import { toggled } from '../../utils/collections'
import { formatCount, plural } from '../../utils/format'
import { rememberProperty } from './names'
import { COLUMN_WIDTH, ink, pillSx, revealChoices, tint } from './palette'
import { useSearch } from './queries'
import RightColumns, { ColumnHeads, RulesRing, InheritAgain, UnsavedDot } from './RightColumns'
import {
	ClassTree,
	RIGHTS,
	RIGHT_LABEL,
	Resolution,
	Target,
	ancestors,
	className,
	hasStagedProperty,
	keyTarget,
	propertyRight,
	sourceLabel,
	targetKey,
} from './rules'

/** A guideline with its class tree and the rights of the chosen group on it. */
export type GuidelineSection = {
	id: string
	name: string
	tree?: ClassTree
	resolution?: Resolution
	/** Rules of the group whose class or property the guideline no longer has. */
	orphanKeys: string[]
}

type Row =
	| { kind: 'guideline'; section: GuidelineSection; matches?: number }
	| { kind: 'class'; section: GuidelineSection; classId: string; depth: number; key: string; matched: boolean }
	| { kind: 'property'; section: GuidelineSection; classId: string; propertyId: string; name: string; propertySet?: string | null; depth: number; key: string }

const ROW_HEIGHT = 36
const GUIDELINE_HEIGHT = 44
const INDENT = 16

const heightOf = (row: Row) => (row.kind === 'guideline' ? GUIDELINE_HEIGHT : ROW_HEIGHT)
const rowHeight = (index: number, { data }: RowData) => heightOf(data.rows[index])

type Filters = { exceptions: boolean; changed: boolean }

type RightsTreeProps = {
	sections: GuidelineSection[]
	editable: boolean
	/** The group has no rule yet: offer to start. */
	noRightsYet: boolean
	onViewAll: () => void
	onCopy: () => void
	/** Target keys the group has unsaved changes on. */
	stagedKeys: ReadonlySet<string>
	selected?: { guidelineId: string; classId: string }
	onSelectClass: (guidelineId: string, classId: string) => void
	/** Sets the rules of the targets, or removes them with null. */
	onSet: (targets: Target[], right: PropertyRight | null) => void
}

/**
 * The classes of every guideline as a tree with the right of the chosen group in three columns. The
 * search filters the tree and keeps the path to each match; a property found shows under its class.
 */
export default memo(function RightsTree({
	sections,
	editable,
	noRightsYet,
	onViewAll,
	onCopy,
	stagedKeys,
	selected,
	onSelectClass,
	onSet,
}: RightsTreeProps) {
	const [search, setSearch] = useState('')
	const [filters, setFilters] = useState<Filters>({ exceptions: false, changed: false })
	const [collapsedGuidelines, setCollapsedGuidelines] = useState<Set<string>>(new Set())
	// Expanded classes by guideline; undefined means the first level, as on opening.
	const [expanded, setExpanded] = useState<Map<string, Set<string>>>(new Map())
	const [selection, setSelection] = useState<Set<string>>(new Set())

	const text = search.trim().toLowerCase()
	const settled = useSettled(text, 300)
	const propertySearch = useSearch(settled)
	const isFiltering = text.length >= 2 || filters.exceptions || filters.changed

	useEffect(() => {
		propertySearch.data?.properties.forEach(hit => rememberProperty(hit.guidelineId, hit.classificationId, hit.propertyId, hit.name))
	}, [propertySearch.data])

	const expandedOf = useCallback(
		(section: GuidelineSection) => expanded.get(section.id) ?? new Set(section.tree?.roots ?? []),
		[expanded],
	)

	const rows = useMemo<Row[]>(() => {
		const result: Row[] = []
		const hits = text.length >= 3 && settled === text ? propertySearch.data?.properties ?? [] : []
		sections.forEach(section => {
			const header: Row = { kind: 'guideline', section }
			result.push(header)

			const tree = section.tree
			if (!tree || collapsedGuidelines.has(section.id)) return

			const classRow = (classId: string, matched = true): Row => ({
				kind: 'class',
				section,
				classId,
				depth: tree.byId.get(classId)?.depth ?? 0,
				key: targetKey({ guidelineId: section.id, classId }),
				matched,
			})

			if (!isFiltering) {
				const open = expandedOf(section)
				let skipBelow = Infinity
				for (const id of tree.order) {
					const node = tree.byId.get(id)!
					if (node.depth > skipBelow) continue
					skipBelow = Infinity
					result.push(classRow(id))
					if (node.children.length > 0 && !open.has(id)) skipBelow = node.depth
				}

				return
			}

			// Filtering: the matching classes and properties, with the path to them.
			const resolution = section.resolution
			const keep = new Set<string>()
			const matched = new Set<string>()
			const propertyHits = new Map<string, typeof hits>()
			const passes = (classId: string, propertyId?: string) => {
				const key = targetKey({ guidelineId: section.id, classId, propertyId })
				if (filters.changed && !stagedKeys.has(key) && (propertyId || !hasStagedProperty(stagedKeys, key))) return false
				if (filters.exceptions) {
					if (propertyId) return !!resolution?.properties.get(classId)?.has(propertyId)
					return !!resolution && (resolution.classes.get(classId)?.isSet || resolution.properties.has(classId))
				}

				return true
			}

			for (const id of tree.order) {
				const node = tree.byId.get(id)!
				const textMatch = text.length < 2 || node.lowerName.includes(text) || node.lowerCode.includes(text)
				if (textMatch && passes(id)) matched.add(id)
			}

			for (const hit of hits) {
				if (hit.guidelineId !== section.id || !tree.byId.has(hit.classificationId) || !passes(hit.classificationId, hit.propertyId)) continue
				const list = propertyHits.get(hit.classificationId) ?? []
				list.push(hit)
				propertyHits.set(hit.classificationId, list)
			}

			const mark = (classId: string) => {
				let current: string | undefined = classId
				while (current && !keep.has(current) && tree.byId.has(current)) {
					keep.add(current)
					current = tree.byId.get(current)?.parent ?? undefined
				}
			}

			matched.forEach(mark)
			propertyHits.forEach((_, classId) => mark(classId))

			let matches = matched.size
			for (const id of tree.order) {
				if (!keep.has(id)) continue
				result.push(classRow(id, matched.has(id)))
				for (const hit of propertyHits.get(id) ?? []) {
					matches++
					result.push({
						kind: 'property',
						section,
						classId: id,
						propertyId: hit.propertyId,
						name: hit.name,
						propertySet: hit.propertySetName,
						depth: (tree.byId.get(id)?.depth ?? 0) + 1,
						key: targetKey({ guidelineId: section.id, classId: id, propertyId: hit.propertyId }),
					})
				}
			}

			;(header as Extract<Row, { kind: 'guideline' }>).matches = matches
		})
		return result
	}, [collapsedGuidelines, expandedOf, filters, isFiltering, propertySearch.data, sections, settled, stagedKeys, text])

	const matchCount = useMemo(
		() => rows.reduce((sum, row) => sum + (row.kind === 'guideline' ? row.matches ?? 0 : 0), 0),
		[rows],
	)
	// What the filter found, not the path to it.
	const selectable = useMemo(
		() => rows.flatMap(row => ((row.kind === 'class' && row.matched) || row.kind === 'property' ? [row.key] : [])),
		[rows],
	)

	// The selection only holds what is shown.
	useEffect(() => {
		setSelection(current => {
			const shown = new Set(selectable)
			const next = new Set([...current].filter(key => shown.has(key)))
			return next.size === current.size ? current : next
		})
	}, [selectable])

	const toggleExpanded = useCallback(
		(section: GuidelineSection, classId: string) =>
			setExpanded(current => new Map(current).set(section.id, toggled(current.get(section.id) ?? new Set(section.tree?.roots ?? []), classId))),
		[],
	)

	const expandAll = (open: boolean) => {
		setCollapsedGuidelines(open ? new Set() : new Set(sections.map(section => section.id)))
		setExpanded(
			new Map(
				sections.map(section => [
					section.id,
					open ? new Set(section.tree?.order.filter(id => (section.tree?.byId.get(id)?.children.length ?? 0) > 0)) : new Set<string>(),
				]),
			),
		)
	}

	const toggleSelected = useCallback((key: string) => setSelection(current => toggled(current, key)), [])

	// The list, and the rows kept on top while scrolling: the guideline and the parent of the first row.
	const [boxRef, size] = useElementSize<HTMLDivElement>()
	const listRef = useListRef(null)
	const [firstRow, setFirstRow] = useState(0)

	const rowIndex = useMemo(() => new Map(rows.flatMap((row, i) => (row.kind === 'class' ? [[row.key, i] as const] : []))), [rows])

	// A class chosen elsewhere, e.g. by the path in the panel or a link, is opened up to and shown.
	const selectedKey = selected ? targetKey({ guidelineId: selected.guidelineId, classId: selected.classId }) : undefined
	useEffect(() => {
		if (!selected) return
		const section = sections.find(s => s.id === selected.guidelineId)
		if (!section?.tree?.byId.has(selected.classId)) return
		const path = ancestors(section.tree, selected.classId)
		setCollapsedGuidelines(current => (current.has(section.id) ? new Set([...current].filter(id => id !== section.id)) : current))
		setExpanded(current => {
			const open = current.get(section.id) ?? new Set(section.tree?.roots ?? [])
			if (path.every(id => open.has(id))) return current
			return new Map(current).set(section.id, new Set([...open, ...path]))
		})
		// Only when the choice changes, not when the tree is read again.
		// eslint-disable-next-line react-hooks/exhaustive-deps
	}, [selectedKey, sections.length])

	// Kept in view while the tree opens up to it; a row already in view does not move.
	const selectedIndex = selectedKey ? rowIndex.get(selectedKey) : undefined
	useEffect(() => {
		if (selectedIndex !== undefined && size.height > 0) listRef.current?.scrollToRow({ index: selectedIndex, align: 'smart' })
	}, [listRef, selectedIndex, size.height])

	const sticky = useMemo(() => {
		const first = rows[firstRow]
		if (!first || first.kind === 'guideline') return { guideline: undefined, parent: undefined }
		let guidelineIndex = firstRow
		while (guidelineIndex > 0 && rows[guidelineIndex].kind !== 'guideline') guidelineIndex--
		const tree = first.section.tree
		const parentId = first.kind === 'property' ? first.classId : tree?.byId.get(first.classId)?.parent ?? undefined
		const parentIndex = parentId ? rowIndex.get(targetKey({ guidelineId: first.section.id, classId: parentId })) : undefined
		return {
			guideline: rows[guidelineIndex] as Extract<Row, { kind: 'guideline' }>,
			parent: parentIndex !== undefined && parentIndex < firstRow + 1 ? (rows[parentIndex] as Extract<Row, { kind: 'class' }>) : undefined,
		}
	}, [firstRow, rowIndex, rows])

	const itemData = useMemo<ItemData>(
		() => ({
			rows,
			editable,
			stagedKeys,
			selected,
			selection,
			text,
			isFiltering,
			collapsedGuidelines,
			expandedOf,
			onSelectClass,
			onSet,
			toggleExpanded,
			toggleSelected,
			toggleGuideline: (id: string) => setCollapsedGuidelines(current => toggled(current, id)),
		}),
		[collapsedGuidelines, editable, expandedOf, isFiltering, onSelectClass, onSet, rows, selected, selection, stagedKeys, text, toggleExpanded, toggleSelected],
	)

	const rowProps = useMemo<RowData>(() => ({ data: itemData }), [itemData])

	const selectedTargets = () => [...selection].map(keyTarget)

	return (
		<Box sx={{ height: '100%', display: 'flex', flexDirection: 'column', minHeight: 0 }}>
			{noRightsYet && editable ? <NoRightsYet onViewAll={onViewAll} onCopy={onCopy} /> : null}
			<Box sx={{ display: 'flex', alignItems: 'center', gap: 1, px: 1.5, py: 1.25, borderBottom: `1px solid ${ink.border}` }}>
				<SearchField
					value={search}
					onChange={setSearch}
					placeholder='Find class or property'
					label='Find class or property'
					clearLabel='Clear the search'
					size='medium'
					active={!!text}
					adornment={
						text.length >= 2 ? (
							<Box component='span' aria-label='Matches' sx={{ fontSize: 12.5, color: ink.muted }}>
								{text.length >= 3 && (settled !== text || propertySearch.isFetching) ? <CircularProgress size={12} /> : formatCount(matchCount)}
							</Box>
						) : null
					}
					sx={{ flex: 1 }}
				/>
				<FilterChip label='Set' active={filters.exceptions} onClick={() => setFilters(f => ({ ...f, exceptions: !f.exceptions }))} />
				{editable ? (
					<FilterChip label='Changed' active={filters.changed} onClick={() => setFilters(f => ({ ...f, changed: !f.changed }))} />
				) : null}
				<Tooltip title='Expand all'>
					<span>
						<IconButton aria-label='Expand all' disabled={isFiltering} onClick={() => expandAll(true)} sx={{ width: 36, height: 36, color: ink.body }}>
							<UnfoldMoreIcon fontSize='small' />
						</IconButton>
					</span>
				</Tooltip>
				<Tooltip title='Collapse all'>
					<span>
						<IconButton aria-label='Collapse all' disabled={isFiltering} onClick={() => expandAll(false)} sx={{ width: 36, height: 36, color: ink.body }}>
							<UnfoldLessIcon fontSize='small' />
						</IconButton>
					</span>
				</Tooltip>
			</Box>

			{selection.size > 0 ? (
				<Box
					role='toolbar'
					aria-label='Selected rows'
					sx={theme => ({ display: 'flex', alignItems: 'center', height: 40, pl: 0.5, pr: 1.5, bgcolor: tint(theme), borderBottom: `1px solid ${ink.border}` })}
				>
					<Checkbox
						size='small'
						checked={selection.size === selectable.length}
						indeterminate={selection.size < selectable.length}
						onChange={() => setSelection(new Set())}
						slotProps={{ input: { 'aria-label': 'Clear the selection' } }}
					/>
					<Box sx={{ fontSize: 13.5, fontWeight: 600, color: 'primary.main', mr: 2 }}>{formatCount(selection.size)} selected</Box>
					{selection.size < selectable.length ? (
						<ButtonBase onClick={() => setSelection(new Set(selectable))} sx={{ fontSize: 13.5, fontWeight: 600, color: 'primary.main', px: 0.5 }}>
							All {formatCount(selectable.length)}
						</ButtonBase>
					) : null}
					<Box sx={{ flex: 1 }} />
					<Box sx={{ display: 'flex', width: COLUMN_WIDTH * 3 }}>
						{RIGHTS.map(right => (
							<Box key={right} sx={{ width: COLUMN_WIDTH, display: 'flex', justifyContent: 'center' }}>
								<ButtonBase
									aria-label={`Set ${formatCount(selection.size)} selected to ${RIGHT_LABEL[right]}`}
									onClick={() => onSet(selectedTargets(), right)}
									sx={theme => ({ ...pillSx(theme, 'choice'), '&:hover': { borderColor: 'primary.main', color: 'primary.main' } })}
								>
									{RIGHT_LABEL[right]}
								</ButtonBase>
							</Box>
						))}
					</Box>
					<InheritAgain visible label='Selected' onClick={() => onSet(selectedTargets(), null)} />
				</Box>
			) : (
				<Box sx={{ display: 'flex', alignItems: 'center', height: 32, pl: 0.5, pr: 1.5, borderBottom: `1px solid ${ink.border}`, bgcolor: ink.head }}>
					{editable ? (
						<Checkbox
							size='small'
							checked={false}
							disabled={selectable.length === 0}
							onChange={() => setSelection(new Set(selectable))}
							slotProps={{ input: { 'aria-label': `Select all ${formatCount(selectable.length)}` } }}
						/>
					) : null}
					<Box sx={{ flex: 1 }} />
					<ColumnHeads />
					<Box sx={{ width: 32 }} />
				</Box>
			)}

			<Box ref={boxRef} sx={{ flex: 1, minHeight: 0, position: 'relative' }}>
				{size.height > 0 ? (
					<List
						listRef={listRef}
						style={{ height: size.height, width: size.width }}
						rowCount={rows.length}
						rowHeight={rowHeight}
						rowComponent={TreeRow}
						rowProps={rowProps}
						overscanCount={12}
						onRowsRendered={({ startIndex }) => setFirstRow(startIndex)}
					/>
				) : null}
				{sticky.guideline && sticky.guideline !== rows[firstRow] ? (
					<Box sx={{ position: 'absolute', top: 0, left: 0, right: 0, zIndex: 2, boxShadow: '0 2px 4px rgba(14,27,51,0.06)' }}>
						<TreeRow index={rows.indexOf(sticky.guideline)} style={{ height: GUIDELINE_HEIGHT }} data={itemData} />
						{sticky.parent ? (
							<TreeRow
								index={rows.indexOf(sticky.parent)}
								style={{ height: ROW_HEIGHT }}
								data={{ ...itemData, breadcrumb: true }}
							/>
						) : null}
					</Box>
				) : null}
			</Box>
		</Box>
	)
})

/** Above the tree while the group has no rule in the use case: everything is No access, with two ways to start. */
function NoRightsYet({ onViewAll, onCopy }: { onViewAll: () => void; onCopy: () => void }) {
	return (
		<Box
			role='note'
			sx={{ display: 'flex', alignItems: 'center', flexWrap: 'wrap', gap: 1.5, px: 1.5, py: 1.25, bgcolor: ink.head, borderBottom: `1px solid ${ink.border}` }}
		>
			<Box sx={{ flex: 1, minWidth: 200 }}>
				<Box sx={{ fontSize: 14, fontWeight: 700, color: ink.text }}>No rights yet</Box>
				<Box sx={{ fontSize: 12.5, color: ink.muted }}>This group has no access to any class in this use case.</Box>
			</Box>
			<Button variant='contained' size='small' startIcon={<VisibilityOutlinedIcon />} onClick={onViewAll} sx={{ height: 32 }}>
				Can view all
			</Button>
			<Button variant='outlined' size='small' color='primary' startIcon={<ContentCopyIcon />} onClick={onCopy} sx={{ height: 32 }}>
				Copy from group
			</Button>
		</Box>
	)
}

function FilterChip({ label, active, onClick }: { label: string; active: boolean; onClick: () => void }) {
	return (
		<ButtonBase
			aria-pressed={active}
			onClick={onClick}
			sx={theme => ({
				height: 30,
				px: 1.5,
				borderRadius: '15px',
				fontSize: 13,
				fontWeight: 600,
				border: `1px solid ${active ? theme.palette.primary.main : ink.field}`,
				bgcolor: active ? tint(theme) : 'background.paper',
				color: active ? 'primary.main' : ink.body,
			})}
		>
			{label}
		</ButtonBase>
	)
}

type ItemData = {
	rows: Row[]
	editable: boolean
	stagedKeys: ReadonlySet<string>
	selected?: { guidelineId: string; classId: string }
	selection: ReadonlySet<string>
	text: string
	isFiltering: boolean
	collapsedGuidelines: ReadonlySet<string>
	expandedOf: (section: GuidelineSection) => Set<string>
	onSelectClass: (guidelineId: string, classId: string) => void
	onSet: (targets: Target[], right: PropertyRight | null) => void
	toggleExpanded: (section: GuidelineSection, classId: string) => void
	toggleSelected: (key: string) => void
	toggleGuideline: (guidelineId: string) => void
	/** The row is shown on top with the path above it. */
	breadcrumb?: boolean
}

/** The text with the searched part marked. */
function Highlighted({ value, text }: { value: string; text: string }) {
	const at = text.length >= 2 ? value.toLowerCase().indexOf(text) : -1
	if (at < 0) return <>{value}</>
	return (
		<>
			{value.slice(0, at)}
			<Box component='mark' sx={theme => ({ bgcolor: tint(theme), color: 'inherit', borderRadius: '2px', px: '1px' })}>
				{value.slice(at, at + text.length)}
			</Box>
			{value.slice(at + text.length)}
		</>
	)
}

type RowData = { data: ItemData }

/** A row of the list (memoized by the list); also drawn on its own for the rows kept on top, there without the list's aria attributes. */
function TreeRow({ index, style, data, ariaAttributes }: Pick<RowComponentProps<RowData>, 'index' | 'style' | 'data'> & Partial<Pick<RowComponentProps<RowData>, 'ariaAttributes'>>) {
	const row = data.rows[index]
	if (!row) return null
	if (row.kind === 'guideline') return <GuidelineRow row={row} style={style} data={data} aria={ariaAttributes} />
	return <ClassOrPropertyRow row={row} style={style} data={data} aria={ariaAttributes} />
}

type RowAria = RowComponentProps['ariaAttributes'] | undefined

function GuidelineRow({ row, style, data, aria }: { row: Extract<Row, { kind: 'guideline' }>; style: CSSProperties; data: ItemData; aria: RowAria }) {
	const { section } = row
	const collapsed = data.collapsedGuidelines.has(section.id)
	const label = data.isFiltering && row.matches === 0 ? 'No matches' : null
	const guidelineKey = targetKey({ guidelineId: section.id })

	return (
		<Box
			{...aria}
			style={style}
			sx={{
				display: 'flex',
				alignItems: 'center',
				pl: data.editable ? 5.5 : 1.5,
				pr: 1.5,
				bgcolor: ink.head,
				borderBottom: `1px solid ${ink.border}`,
				boxSizing: 'border-box',
				...revealChoices,
			}}
		>
			<IconButton
				size='small'
				aria-label={collapsed ? `Expand ${section.name}` : `Collapse ${section.name}`}
				onClick={() => data.toggleGuideline(section.id)}
				sx={{ width: 28, height: 28, mr: 0.5 }}
			>
				{collapsed ? <ChevronRightIcon fontSize='small' /> : <ExpandMoreIcon fontSize='small' />}
			</IconButton>
			<Box sx={{ fontSize: 14.5, fontWeight: 700, color: ink.text, whiteSpace: 'nowrap' }}>{section.name}</Box>
			<Box sx={{ ml: 1, fontSize: 12.5, color: ink.muted, whiteSpace: 'nowrap' }}>{label}</Box>
			{section.orphanKeys.length > 0 ? (
				<Tooltip
					title={`${plural(section.orphanKeys.length, 'rule is', 'rules are')} on classes or properties the guideline no longer has. Kept, and applied again if they return.`}
				>
					<Box component='span' sx={{ ml: 1, display: 'inline-flex', alignItems: 'center', gap: 0.25, fontSize: 12, color: ink.muted }}>
						{formatCount(section.orphanKeys.length)} gone
						{data.editable ? (
							<IconButton
								size='small'
								aria-label='Remove the rules that are gone'
								onClick={() => data.onSet(section.orphanKeys.map(keyTarget), null)}
								sx={{ width: 24, height: 24 }}
							>
								<DeleteSweepOutlinedIcon sx={{ fontSize: 15 }} />
							</IconButton>
						) : null}
					</Box>
				</Tooltip>
			) : null}
			{data.stagedKeys.has(guidelineKey) ? (
				<Box sx={{ ml: 1 }}>
					<UnsavedDot />
				</Box>
			) : null}
			<Box sx={{ flex: 1 }} />
			{section.resolution ? (
				<RightColumns
					right={section.resolution.guidelineRule ?? PropertyRight.NONE}
					isSet={section.resolution.guidelineRule !== undefined}
					source='Not set'
					editable={data.editable}
					label={section.name}
					onSet={right => data.onSet([{ guidelineId: section.id }], right)}
				/>
			) : null}
			<InheritAgain
				visible={data.editable && section.resolution?.guidelineRule !== undefined}
				label={section.name}
				title='Remove'
				onClick={() => data.onSet([{ guidelineId: section.id }], null)}
			/>
		</Box>
	)
}

function ClassOrPropertyRow({
	row,
	style,
	data,
	aria,
}: {
	row: Extract<Row, { kind: 'class' | 'property' }>
	style: CSSProperties
	data: ItemData
	aria: RowAria
}) {
	const { section } = row
	const tree = section.tree!
	const resolution = section.resolution
	const node = tree.byId.get(row.classId)
	const isClass = row.kind === 'class'
	const resolved = isClass ? resolution?.classes.get(row.classId) : undefined
	const property = !isClass && resolution ? propertyRight(resolution, row.classId, row.propertyId) : undefined
	const right = resolved?.right ?? property?.right ?? PropertyRight.NONE
	const isSet = resolved?.isSet ?? property?.isSet ?? false
	const source = isClass ? sourceLabel(resolved, tree, section.name) : isSet ? undefined : `From ${className(tree, row.classId)}`
	const isChosen = isClass && data.selected?.guidelineId === section.id && data.selected.classId === row.classId
	const hasChildren = isClass && (node?.children.length ?? 0) > 0
	const open = isClass && (data.isFiltering || data.expandedOf(section).has(row.classId))
	const unsaved = data.stagedKeys.has(row.key) || (isClass && hasStagedProperty(data.stagedKeys, row.key))
	const label = isClass ? node?.name ?? row.classId : `${row.name} of ${node?.name ?? row.classId}`
	const breadcrumb = data.breadcrumb && isClass ? tree.byId.get(row.classId)?.parent : undefined

	let path: ReactNode = null
	if (breadcrumb) {
		const grand = tree.byId.get(row.classId)?.parent ? tree.byId.get(tree.byId.get(row.classId)!.parent!)?.parent : undefined
		path = (
			<Box component='span' sx={{ fontSize: 12.5, color: ink.muted, whiteSpace: 'nowrap', mr: 0.75 }}>
				… ›{grand ? ` ${className(tree, grand)} ›` : ''}
			</Box>
		)
	}

	return (
		<Box
			{...aria}
			style={style}
			onClick={() => data.onSelectClass(section.id, row.classId)}
			sx={theme => ({
				display: 'flex',
				alignItems: 'center',
				pl: 0.5,
				pr: 1.5,
				boxSizing: 'border-box',
				borderBottom: `1px solid ${ink.line}`,
				cursor: 'pointer',
				bgcolor: isChosen || data.selection.has(row.key) ? tint(theme) : 'background.paper',
				'&:hover': { bgcolor: isChosen ? tint(theme) : NEUTRAL_HOVER },
				'& .row-check': { opacity: data.selection.size > 0 ? 1 : 0 },
				'&:hover .row-check, & .row-check.Mui-focusVisible': { opacity: 1 },
				...revealChoices,
			})}
		>
			<Box sx={{ width: 38, flex: 'none', display: 'flex', justifyContent: 'center' }}>
				{data.editable ? (
					<Checkbox
						className='row-check'
						size='small'
						checked={data.selection.has(row.key)}
						onClick={event => event.stopPropagation()}
						onChange={() => data.toggleSelected(row.key)}
						slotProps={{ input: { 'aria-label': `Select ${label}` } }}
					/>
				) : null}
			</Box>
			<Box sx={{ width: row.depth * INDENT, flex: 'none' }} />
			<Box sx={{ width: 28, flex: 'none', display: 'flex', justifyContent: 'center' }}>
				{hasChildren && !data.breadcrumb ? (
					<IconButton
						size='small'
						aria-label={open ? `Collapse ${label}` : `Expand ${label}`}
						disabled={data.isFiltering}
						onClick={event => {
							event.stopPropagation()
							data.toggleExpanded(section, row.classId)
						}}
						sx={{ width: 26, height: 26 }}
					>
						{open ? <ExpandMoreIcon sx={{ fontSize: 18 }} /> : <ChevronRightIcon sx={{ fontSize: 18 }} />}
					</IconButton>
				) : !isClass ? (
					<Box component='span' aria-hidden sx={{ width: 7, height: 7, border: `1.5px solid ${ink.faint}`, transform: 'rotate(45deg)', boxSizing: 'border-box' }} />
				) : null}
			</Box>
			<Box sx={{ minWidth: 0, flex: 1, display: 'flex', alignItems: 'center', gap: 0.75, overflow: 'hidden' }}>
				{path}
				<OverflowTooltip
					title={isClass ? node?.name ?? row.classId : row.name}
					sx={{ flexShrink: 0, maxWidth: '100%', fontSize: 14, fontWeight: isChosen ? 600 : 500, color: isChosen ? 'primary.main' : ink.text }}
				>
					<Highlighted value={isClass ? node?.name ?? row.classId : row.name} text={data.text} />
				</OverflowTooltip>
				{isClass && node?.code && node.code !== node.name ? (
					<Box component='span' sx={{ fontSize: 12.5, color: ink.muted, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis', minWidth: 0 }}>
						<Highlighted value={node.code} text={data.text} />
					</Box>
				) : null}
				{!isClass && row.propertySet ? (
					<Box component='span' sx={{ fontSize: 12.5, color: ink.muted, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis', minWidth: 0 }}>
						{row.propertySet}
					</Box>
				) : null}
				{unsaved ? <UnsavedDot /> : null}
				{isClass && resolution?.rulesBelow.has(row.classId) ? <RulesRing /> : null}
			</Box>
			<RightColumns
				right={right}
				isSet={isSet}
				source={source}
				editable={data.editable}
				label={label}
				onSet={value => data.onSet([keyTarget(row.key)], value)}
			/>
			<InheritAgain visible={data.editable && isSet} label={label} onClick={() => data.onSet([keyTarget(row.key)], null)} />
		</Box>
	)
}
