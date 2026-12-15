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
import CircularProgress from '@mui/material/CircularProgress'
import Typography from '@mui/material/Typography'
import { useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { AccessRulesService, PropertyRight, UseCaseDTO } from '../../api/AccessService'
import SplitDivider from '../../components/SplitDivider'
import UnsavedChangesDialog from '../../components/UnsavedChangesDialog'
import useElementSize from '../../hooks/useElementSize'
import useIsAdmin from '../../hooks/useIsAdmin'
import useStoredWidth from '../../hooks/useStoredWidth'
import useUnsavedChangesGuard from '../../hooks/useUnsavedChangesGuard'
import { byName } from '../../utils/collections'
import { plural } from '../../utils/format'
import { readStored, writeStored } from '../../utils/storage'
import { describeApiError } from '../AccessRightsTransfer/accessRightsFile'
import ExportAccessRightsDialog from '../AccessRightsTransfer/ExportAccessRightsDialog'
import { dismissNotice, notify } from '../progress/progressBoard'
import ImportAccessRightsDialog from '../AccessRightsTransfer/ImportAccessRightsDialog'
import { endSaving, startSaving, useStreamProgress } from '../ConsumptionProgress/progressStore'
import { useGuidelines, useUseCases, useUserGroups } from '../ProjectOverview/hooks'
import Tour from '../tour/Tour'
import { TOUR_KEY, TOUR_MODULE_NAME, TOUR_PANELS } from '../tour/tourContent'
import ClassPanel from './ClassPanel'
import CopyRulesDialog from './CopyRulesDialog'
import GroupList from './GroupList'
import { propertyName } from './names'
import { ink } from './palette'
import { RULES_KEY, useClassTrees, useRules } from './queries'
import ReviewDialog, { ReviewLine } from './ReviewDialog'
import RightsHeader from './RightsHeader'
import { NothingToGrant } from './RightsStates'
import RightsTree, { GuidelineSection } from './RightsTree'
import {
	Draft,
	EMPTY_DRAFT,
	NO_RULES,
	Resolution,
	Target,
	countChanges,
	effectiveRules,
	indexRules,
	keyTarget,
	orphanKey,
	propertyRight,
	resolve,
	resolveCached,
	rulesByGuideline,
	stage,
	targetKey,
} from './rules'

/** The use case chosen last, so the page opens with it again. */
const REMEMBERED_USE_CASE = 'access.useCase'

/** The widths of the panes: the groups, the least the tree keeps, and the class panel. */
const GROUPS_WIDTH = 252
/** Enough for a row six levels deep to keep its three columns beside a scrollbar. */
const TREE_MIN = 500
const PANEL_MIN = 420
const PANEL_DEFAULT = 560
/** The class panel may always be this wide, even when the tree then gets narrower than its least. */
const PANEL_FLOOR = 448
const PANEL_MAX = 960
/** The divider between the tree and the class panel. */
const DIVIDER = 12

/** The width of the class panel the user chose, per browser. */
const PANEL_WIDTH_KEY = 'access.classPanelWidth'

/** The one notice saying the page shows what was read last. */
const REFETCH_ERROR_NOTICE = 'access.refetchError'

/** Something the user asked for that would throw the unsaved changes away, held back until they decide. */
type PendingAction = { label: string; proceed: () => void }

const panel = { bgcolor: 'background.paper', border: `1px solid ${ink.border}`, borderRadius: '12px', minHeight: 0, overflow: 'hidden' }

const spinner = (
	<Box sx={{ display: 'flex', justifyContent: 'center', py: 10 }}>
		<CircularProgress />
	</Box>
)

/**
 * The rights of a use case, one group at a time: optional rules on a guideline, its classes and their
 * properties, the nearest rule winning; where none applies, No access. Changes are staged and saved
 * together; the server expands them and publishes one event per class whose rights changed. The page
 * shows only what Access holds: rules, groups from Keycloak, and the guidelines and use cases of its
 * own projections.
 */
export default function RightsPage() {
	const queryClient = useQueryClient()
	const isAdmin = useIsAdmin()
	const [params, setParams] = useSearchParams()
	const guidelineProgress = useStreamProgress('guidelines')
	// A guideline arrives in batches; the snackbar refetches its classes once the projection caught up.
	const arriving = (guidelineProgress?.pending ?? 0) > 0

	const useCasesQuery = useUseCases()
	const groupsQuery = useUserGroups()
	const guidelinesQuery = useGuidelines()

	const useCases = useMemo(() => [...(useCasesQuery.data ?? [])].sort(byName), [useCasesQuery.data])
	const groups = useMemo(() => [...(groupsQuery.data ?? [])].sort(byName), [groupsQuery.data])
	const guidelines = useMemo(() => [...(guidelinesQuery.data ?? [])].filter(g => !!g.id).sort(byName), [guidelinesQuery.data])
	const { trees, isPending: treesPending } = useClassTrees(guidelines)

	const useCase = useCases.find(u => u.id === params.get('useCase')) ?? useCases.find(u => u.id === readStored(REMEMBERED_USE_CASE)) ?? useCases[0]
	const group = groups.find(g => g.id === params.get('group')) ?? groups[0]
	const groupId = group?.id ?? ''

	const rulesQuery = useRules(useCase?.id)
	const { byGroup: saved, orphaned } = useMemo(() => indexRules(rulesQuery.data?.rules), [rulesQuery.data])

	const [draft, setDraft] = useState<Draft>(EMPTY_DRAFT)
	const changeCount = countChanges(draft)
	const changedGroups = useMemo(() => new Set(draft.keys()), [draft])
	const staged = draft.get(groupId)
	const stagedKeys = useMemo<ReadonlySet<string>>(() => new Set(staged?.keys() ?? []), [staged])
	const rules = useMemo(() => effectiveRules(saved.get(groupId), staged), [groupId, saved, staged])

	const sections = useMemo<GuidelineSection[]>(() => {
		const split = rulesByGuideline(rules)
		return guidelines
			.filter(guideline => trees.has(guideline.id!))
			.map(guideline => {
				const tree = trees.get(guideline.id!)
				const guidelineRules = split.get(guideline.id!) ?? NO_RULES
				return {
					id: guideline.id!,
					name: guideline.name || guideline.id!,
					tree,
					// Worked out again only for the guideline whose rules changed.
					resolution: tree ? resolveCached(tree, guidelineRules) : undefined,
					orphanKeys: [...guidelineRules.keys()].filter(key => orphaned.has(orphanKey(groupId, key))),
				}
			})
	}, [groupId, guidelines, orphaned, rules, trees])

	const navigate = useCallback(
		(next: Record<string, string | undefined>) =>
			setParams(current => {
				const result = new URLSearchParams(current)
				Object.entries(next).forEach(([key, value]) => (value ? result.set(key, value) : result.delete(key)))
				return result
			}),
		[setParams],
	)

	const selectedGuideline = params.get('guideline') ?? undefined
	const selectedClass = params.get('class') ?? undefined
	const selected = useMemo(
		() => (selectedGuideline && selectedClass ? { guidelineId: selectedGuideline, classId: selectedClass } : undefined),
		[selectedClass, selectedGuideline],
	)
	const selectedSection = sections.find(section => section.id === selectedGuideline)

	const onSetMany = useCallback(
		(changes: [string, PropertyRight | null][]) => {
			if (groupId) setDraft(current => stage(current, groupId, saved.get(groupId), changes))
		},
		[groupId, saved],
	)

	const onSet = useCallback(
		(targets: Target[], right: PropertyRight | null) => onSetMany(targets.map(target => [targetKey(target), right])),
		[onSetMany],
	)

	const onSelectClass = useCallback((guidelineId: string, classId: string) => navigate({ guideline: guidelineId, class: classId }), [navigate])
	const onSelectPanelClass = useCallback(
		(classId: string) => selectedGuideline && onSelectClass(selectedGuideline, classId),
		[onSelectClass, selectedGuideline],
	)

	const viewAll = useCallback(
		() => onSetMany(sections.map(section => [targetKey({ guidelineId: section.id }), PropertyRight.READ])),
		[onSetMany, sections],
	)

	// Copying: the rules of another group, per guideline, staged over those of this one.
	const [isCopyOpen, setCopyOpen] = useState(false)
	const openCopy = useCallback(() => setCopyOpen(true), [])
	const copyFrom = (fromGroupId: string, guidelineIds: string[]) => {
		const source = effectiveRules(saved.get(fromGroupId), draft.get(fromGroupId))
		const inGuidelines = (key: string) => guidelineIds.includes(keyTarget(key).guidelineId)
		const changes: [string, PropertyRight | null][] = [
			...[...rules.keys()].filter(key => inGuidelines(key) && !source.has(key)).map(key => [key, null] as [string, null]),
			...[...source].filter(([key]) => inGuidelines(key)).map(([key, right]) => [key, right] as [string, PropertyRight]),
		]
		onSetMany(changes)
		setCopyOpen(false)

		const from = groups.find(g => g.id === fromGroupId)?.name
		notify({ severity: 'info', title: `Copied from ${from}; not saved yet` })
	}

	// Saving; the snackbar shows the request, then the rights being prepared and published.
	const [isSaving, setSaving] = useState(false)

	const save = async (): Promise<boolean> => {
		if (!useCase || changeCount === 0) return true
		setSaving(true)

		const snapshot = draft
		const entries = [...snapshot]
		const savedOf =
			entries.length === 1 ? (groups.find(g => g.id === entries[0][0])?.name ?? 'a group') : plural(entries.length, 'group', 'groups')
		startSaving(`Saving rights of ${savedOf} in ${useCase.name}`)

		const results = await Promise.allSettled(
			entries.map(([savedGroupId, changes]) =>
				AccessRulesService.commitAccessRulesAsync(useCase.id, savedGroupId, {
					changes: [...changes].map(([key, right]) => {
						const target = keyTarget(key)
						return { guidelineId: target.guidelineId, classificationId: target.classId ?? null, propertyId: target.propertyId ?? null, right }
					}),
				}),
			),
		)

		const savedGroups: string[] = []
		results.forEach((result, i) => {
			const savedGroupId = entries[i][0]
			if (result.status === 'fulfilled') savedGroups.push(savedGroupId)
			else
				notify({
					severity: 'error',
					title: `${groups.find(g => g.id === savedGroupId)?.name ?? 'A group'}: ${describeApiError(result.reason, 'Saving failed')}`,
				})
		})
		endSaving(savedGroups.length > 0)

		// The rules are read again before the changes leave the draft, so no row shows the old state.
		await queryClient.invalidateQueries({ queryKey: [RULES_KEY, useCase.id] })
		setDraft(current => {
			const next = new Map(current)
			for (const id of savedGroups) {
				// Changes made while saving stay.
				const left = new Map(current.get(id))
				snapshot.get(id)?.forEach((right, key) => {
					if (left.get(key) === right) left.delete(key)
				})
				if (left.size === 0) next.delete(id)
				else next.set(id, left)
			}

			return next
		})
		setSaving(false)
		return savedGroups.length === entries.length
	}

	// Unsaved changes
	const [pendingAction, setPendingAction] = useState<PendingAction | null>(null)
	const requestAction = (label: string, proceed: () => void) => {
		if (changeCount > 0) setPendingAction({ label, proceed })
		else proceed()
	}

	useUnsavedChangesGuard({ enabled: changeCount > 0, onBlocked: proceed => requestAction('leave this page', proceed) })

	const chooseUseCase = (next: UseCaseDTO) => {
		if (next.id === useCase?.id) return
		requestAction('switch to another use case', () => {
			setDraft(EMPTY_DRAFT)
			writeStored(REMEMBERED_USE_CASE, next.id)
			navigate({ useCase: next.id })
		})
	}

	const discard = () => {
		notify({ severity: 'info', title: `Discarded ${plural(changeCount, 'change', 'changes')}` })
		setDraft(EMPTY_DRAFT)
	}

	// The review: per staged change what it was and what it becomes.
	const [isReviewOpen, setReviewOpen] = useState(false)
	const reviewLines = useMemo<ReviewLine[]>(() => {
		if (!isReviewOpen) return []
		const lines: ReviewLine[] = []
		for (const [lineGroupId, changes] of draft) {
			const before = saved.get(lineGroupId) ?? NO_RULES
			const after = effectiveRules(before, changes)
			const groupName = groups.find(g => g.id === lineGroupId)?.name ?? lineGroupId

			// Each guideline is resolved once before and once after the changes of the group.
			const resolutions = new Map<string, { from: Resolution; to: Resolution } | undefined>()
			const resolutionsOf = (guidelineId: string) => {
				if (!resolutions.has(guidelineId)) {
					const tree = trees.get(guidelineId)
					resolutions.set(guidelineId, tree && { from: resolve(tree, before), to: resolve(tree, after) })
				}

				return resolutions.get(guidelineId)
			}

			for (const [key, right] of changes) {
				const { guidelineId, classId, propertyId } = keyTarget(key)
				const savedRight = before.get(key) ?? PropertyRight.NONE
				const stagedRight = right ?? PropertyRight.NONE
				let line: Pick<ReviewLine, 'what' | 'context' | 'from' | 'to' | 'inherits'>
				if (!classId) {
					line = { what: guidelines.find(g => g.id === guidelineId)?.name ?? guidelineId, from: savedRight, to: stagedRight, inherits: false }
				} else {
					const node = trees.get(guidelineId)?.byId.get(classId)
					const resolved = resolutionsOf(guidelineId)
					line = propertyId
						? {
								what: propertyName(key, propertyId),
								context: node?.name,
								from: resolved ? propertyRight(resolved.from, classId, propertyId).right : savedRight,
								to: resolved ? propertyRight(resolved.to, classId, propertyId).right : stagedRight,
								inherits: right === null,
							}
						: {
								what: node?.name ?? classId,
								context: node?.code && node.code !== node.name ? node.code : undefined,
								from: resolved?.from.classes.get(classId)?.right ?? savedRight,
								to: resolved?.to.classes.get(classId)?.right ?? stagedRight,
								inherits: right === null,
							}
				}

				lines.push({ groupId: lineGroupId, groupName, key, ...line })
			}
		}

		return lines
	}, [draft, groups, guidelines, isReviewOpen, saved, trees])

	const undo = (line: ReviewLine) =>
		setDraft(current => stage(current, line.groupId, saved.get(line.groupId), [[line.key, saved.get(line.groupId)?.get(line.key) ?? null]]))

	// Rights files
	const [isExportOpen, setExportOpen] = useState(false)
	const [isImportOpen, setImportOpen] = useState(false)

	// The class panel's width: chosen by dragging the divider, never so wide that the tree gets too narrow.
	const [gridRef, gridSize] = useElementSize<HTMLDivElement>()
	const [chosenWidth, setChosenWidth] = useStoredWidth(PANEL_WIDTH_KEY)
	const panelMax = Math.min(PANEL_MAX, Math.max(PANEL_FLOOR, gridSize.width - DIVIDER - GROUPS_WIDTH - TREE_MIN))
	const panelWidth = Math.min(panelMax, Math.max(PANEL_MIN, chosenWidth ?? PANEL_DEFAULT))

	// What the page shows
	const isLoading = useCasesQuery.isPending || groupsQuery.isPending || guidelinesQuery.isPending || (treesPending && trees.size === 0)
	// A failed refetch keeps what was read; the error page is for a page without data.
	const isError = useCasesQuery.isLoadingError || groupsQuery.isLoadingError || guidelinesQuery.isLoadingError || rulesQuery.isLoadingError
	const isRefetchError = useCasesQuery.isRefetchError || groupsQuery.isRefetchError || guidelinesQuery.isRefetchError || rulesQuery.isRefetchError
	const isEmpty = useCases.length === 0 || groups.length === 0 || sections.length === 0
	const hasRules = rulesQuery.data !== undefined
	const editable = isAdmin && !!useCase && !!group && hasRules
	const noRightsYet = hasRules && rules.size === 0

	useEffect(() => {
		if (!isRefetchError) return
		notify({ id: REFETCH_ERROR_NOTICE, severity: 'warning', title: 'The service did not answer; showing the last state.' })
		return () => {
			dismissNotice(REFETCH_ERROR_NOTICE)
		}
	}, [isRefetchError])

	const content = () => {
		if (isLoading) return spinner

		if (isError)
			return (
				<Box sx={{ maxWidth: 560, mx: 'auto', mt: 6, p: 4, textAlign: 'center', ...panel }}>
					<Typography sx={{ fontSize: 18, fontWeight: 700, color: ink.text }}>The rights could not be loaded</Typography>
					<Typography sx={{ mt: 1, fontSize: 13.5, color: ink.muted }}>The service did not answer. Nothing was changed; reload the page to try again.</Typography>
					<Button variant='outlined' sx={{ mt: 2.5 }} onClick={() => window.location.reload()}>
						Reload
					</Button>
				</Box>
			)

		if (isEmpty)
			return (
				<Box sx={{ px: { xs: 2, md: 5 }, py: 4 }}>
					<NothingToGrant
						steps={[
							{
								title: 'A guideline',
								done: sections.length > 0,
								text:
									sections.length > 0
										? `${sections.map(s => s.name).slice(0, 3).join(' and ')} received.`
										: arriving
											? 'A guideline is arriving; its classes show up here as they come.'
											: 'The classes rights are given on. Once a guideline is published, its classes show up here by themselves.',
								aside: sections.length > 0 ? plural(sections.length, 'guideline', 'guidelines') : undefined,
							},
							{
								title: 'A use case',
								done: useCases.length > 0,
								text:
									useCases.length > 0
										? `${useCases.map(u => u.name).slice(0, 3).join(', ')}${useCases.length > 3 ? ' and more' : ''}.`
										: 'The context the rights hold in. Once one is created, it shows up here by itself.',
								aside: useCases.length > 0 ? plural(useCases.length, 'use case', 'use cases') : undefined,
							},
							{
								title: 'User groups',
								done: groups.length > 0,
								text:
									groups.length > 0
										? `${groups.map(g => g.name).slice(0, 5).join(', ')}${groups.length > 5 ? ' and more' : ''} – kept in Keycloak.`
										: 'The groups people are in, kept in Keycloak. They show up here by themselves.',
								aside: groups.length > 0 ? plural(groups.length, 'group', 'groups') : undefined,
							},
						]}
					/>
				</Box>
			)

		return (
			<Box
				ref={gridRef}
				sx={{
					height: '100%',
					display: 'grid',
					gridTemplateColumns: `${GROUPS_WIDTH}px minmax(0, 1fr) ${DIVIDER}px ${panelWidth}px`,
					p: 1.5,
					boxSizing: 'border-box',
				}}
			>
				<Box sx={{ ...panel, mr: 1.5 }}>
					<GroupList
						groups={groups}
						selectedId={groupId}
						changed={changedGroups}
						onSelect={id => navigate({ group: id })}
					/>
				</Box>
				<Box sx={panel}>
					{rulesQuery.isPending ? (
						spinner
					) : (
						<RightsTree
							key={groupId}
							sections={sections}
							editable={editable}
							noRightsYet={noRightsYet}
							onViewAll={viewAll}
							onCopy={openCopy}
							stagedKeys={stagedKeys}
							selected={selected}
							onSelectClass={onSelectClass}
							onSet={onSet}
						/>
					)}
				</Box>
				<SplitDivider
					width={panelWidth}
					min={PANEL_MIN}
					max={panelMax}
					label='Width of the class panel'
					onChange={setChosenWidth}
					onReset={() => setChosenWidth(undefined)}
				/>
				<Box sx={panel}>
					<ClassPanel
						guidelineName={selectedSection?.name ?? ''}
						tree={selectedSection?.tree}
						resolution={selectedSection?.resolution}
						classId={selectedClass}
						editable={editable}
						stagedKeys={stagedKeys}
						onSelectClass={onSelectPanelClass}
						onSet={onSet}
					/>
				</Box>
			</Box>
		)
	}

	return (
		<Box sx={{ display: 'flex', flexDirection: 'column', height: '100%', minHeight: 0, bgcolor: 'background.default' }}>
			<Tour tourKey={TOUR_KEY} moduleName={TOUR_MODULE_NAME} panels={TOUR_PANELS} />
			<RightsHeader
				useCases={useCases}
				selected={useCase}
				onChange={chooseUseCase}
				isAdmin={isAdmin}
				changeCount={changeCount}
				isSaving={isSaving}
				canAct={!!useCase && !!group}
				onReview={() => setReviewOpen(true)}
				onDiscard={discard}
				onSave={() => void save()}
				onCopy={openCopy}
				onExport={() => setExportOpen(true)}
				onImport={() => setImportOpen(true)}
			/>
			<Box sx={{ flex: 1, minHeight: 0, overflow: 'auto' }}>{content()}</Box>

			<ReviewDialog
				open={isReviewOpen && changeCount > 0}
				lines={reviewLines}
				isSaving={isSaving}
				onUndo={undo}
				onDiscardAll={() => {
					setReviewOpen(false)
					discard()
				}}
				onSave={async () => {
					if (await save()) setReviewOpen(false)
				}}
				onClose={() => setReviewOpen(false)}
			/>
			<CopyRulesDialog
				open={isCopyOpen}
				groups={groups.filter(g => g.id !== groupId)}
				guidelines={sections.map(section => ({ id: section.id, name: section.name }))}
				onClose={() => setCopyOpen(false)}
				onCopy={copyFrom}
			/>
			<ExportAccessRightsDialog
				open={isExportOpen}
				onClose={() => setExportOpen(false)}
				useCase={useCase}
				groups={groups}
				initialGroupId={groupId}
				changedGroupIds={changedGroups}
			/>
			<ImportAccessRightsDialog
				open={isImportOpen}
				onClose={() => setImportOpen(false)}
				currentUseCase={useCase}
				currentUserGroup={group}
				hasChanges={(useCaseId, id) => useCaseId === useCase?.id && changedGroups.has(id)}
			/>
			<UnsavedChangesDialog
				open={pendingAction !== null}
				changeCount={changeCount}
				action={pendingAction?.label ?? 'continue'}
				isSaving={isSaving}
				onStay={() => setPendingAction(null)}
				onDiscard={() => {
					setDraft(EMPTY_DRAFT)
					pendingAction?.proceed()
					setPendingAction(null)
				}}
				onSave={async () => {
					if (!(await save())) return
					pendingAction?.proceed()
					setPendingAction(null)
				}}
			/>
		</Box>
	)
}
