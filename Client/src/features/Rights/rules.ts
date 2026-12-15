// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { AccessRuleDTO, GuidelineClassDTO, PropertyRight } from '../../api/AccessService'
import { byName } from '../../utils/collections'
import { lastSegment } from '../../utils/format'

/** The three rights, in the order of the columns. */
export const RIGHTS: PropertyRight[] = [PropertyRight.NONE, PropertyRight.READ, PropertyRight.WRITE]

export const RIGHT_LABEL: Record<PropertyRight, string> = {
	[PropertyRight.NONE]: 'No access',
	[PropertyRight.READ]: 'Can view',
	[PropertyRight.WRITE]: 'Can edit',
}

/** What a rule targets: a guideline, a class of it, or a property of a class. */
export type Target = { guidelineId: string; classId?: string; propertyId?: string }

const SEP = '\u0001'

export const targetKey = (target: Target) => [target.guidelineId, target.classId ?? '', target.propertyId ?? ''].join(SEP)

export const keyTarget = (key: string): Target => {
	const [guidelineId, classId, propertyId] = key.split(SEP)
	return { guidelineId, classId: classId || undefined, propertyId: propertyId || undefined }
}

/** The rules of one group, by target key. */
export type Rules = ReadonlyMap<string, PropertyRight>

/** Staged changes of one group, by target key: a right sets the rule, null removes it. */
export type Staged = ReadonlyMap<string, PropertyRight | null>

/** Staged changes of every group. */
export type Draft = ReadonlyMap<string, Staged>

export const EMPTY_DRAFT: Draft = new Map()

export const NO_RULES: Rules = new Map()

/** The rules of every group of a use case, and the targets that are gone. */
export function indexRules(rules: AccessRuleDTO[] | undefined): { byGroup: Map<string, Rules>; orphaned: Set<string> } {
	const byGroup = new Map<string, Map<string, PropertyRight>>()
	const orphaned = new Set<string>()
	for (const rule of rules ?? []) {
		const key = targetKey({ guidelineId: rule.guidelineId, classId: rule.classificationId ?? undefined, propertyId: rule.propertyId ?? undefined })
		let group = byGroup.get(rule.userGroupId)
		if (!group) byGroup.set(rule.userGroupId, (group = new Map()))
		group.set(key, rule.right)
		if (rule.isOrphaned) orphaned.add(orphanKey(rule.userGroupId, key))
	}

	return { byGroup, orphaned }
}

export const orphanKey = (groupId: string, key: string) => `${groupId}${SEP}${key}`

/** The rules of a group split by guideline. */
export function rulesByGuideline(rules: Rules): Map<string, Rules> {
	const result = new Map<string, Map<string, PropertyRight>>()
	rules.forEach((right, key) => {
		const guidelineId = key.slice(0, key.indexOf(SEP))
		let guideline = result.get(guidelineId)
		if (!guideline) result.set(guidelineId, (guideline = new Map()))
		guideline.set(key, right)
	})
	return result
}

const sameRules = (a: Rules, b: Rules) => a === b || (a.size === b.size && [...a].every(([key, right]) => b.get(key) === right))

/** The class keys of the staged property changes, per set of staged keys. */
const stagedClasses = new WeakMap<ReadonlySet<string>, Set<string>>()

/** Whether a property of the class has a staged change; classKey is the target key of the class. */
export function hasStagedProperty(stagedKeys: ReadonlySet<string>, classKey: string) {
	let classes = stagedClasses.get(stagedKeys)
	if (!classes) {
		classes = new Set()
		for (const key of stagedKeys) {
			const { guidelineId, classId, propertyId } = keyTarget(key)
			if (classId && propertyId) classes.add(targetKey({ guidelineId, classId }))
		}

		stagedClasses.set(stagedKeys, classes)
	}

	return classes.has(classKey)
}

/** The rules of a group with its staged changes on top. */
export function effectiveRules(saved: Rules | undefined, staged: Staged | undefined): Rules {
	if (!staged || staged.size === 0) return saved ?? NO_RULES
	const result = new Map(saved ?? NO_RULES)
	staged.forEach((right, key) => (right === null ? result.delete(key) : result.set(key, right)))
	return result
}

/**
 * Stages changes of one group. A change back to what is saved leaves the draft, so the draft only
 * holds what differs.
 */
export function stage(draft: Draft, groupId: string, saved: Rules | undefined, changes: [string, PropertyRight | null][]): Draft {
	const next = new Map(draft)
	const group = new Map(draft.get(groupId) ?? [])
	for (const [key, right] of changes) {
		const savedRight = saved?.get(key) ?? null
		if (right === savedRight) group.delete(key)
		else group.set(key, right)
	}

	if (group.size === 0) next.delete(groupId)
	else next.set(groupId, group)
	return next
}

export const countChanges = (draft: Draft) => [...draft.values()].reduce((sum, group) => sum + group.size, 0)

/** One class of a guideline in its tree, with its name and code in lower case for the search. */
export type ClassNode = GuidelineClassDTO & { depth: number; children: string[]; lowerName: string; lowerCode: string }

/** The class tree of a guideline: classes by id, roots, and every class in tree order. */
export type ClassTree = {
	guidelineId: string
	byId: Map<string, ClassNode>
	roots: string[]
	/** Every class, parents before children, siblings by name. */
	order: string[]
}

/** Builds the tree from the compact class list; a parent the guideline does not hold makes a root. */
export function buildTree(guidelineId: string, classes: GuidelineClassDTO[]): ClassTree {
	const byId = new Map<string, ClassNode>(
		classes.map(c => [c.id, { ...c, depth: 0, children: [], lowerName: c.name.toLowerCase(), lowerCode: (c.code ?? '').toLowerCase() }]),
	)
	const roots: string[] = []
	for (const node of byId.values()) {
		const parent = node.parent ? byId.get(node.parent) : undefined
		if (parent && parent.id !== node.id) parent.children.push(node.id)
		else roots.push(node.id)
	}

	const compare = (a: string, b: string) => byName(byId.get(a)!, byId.get(b)!)
	roots.sort(compare)

	const order: string[] = []
	const seen = new Set<string>()
	const visit = (id: string, depth: number) => {
		if (seen.has(id)) return
		seen.add(id)

		const node = byId.get(id)!
		node.depth = depth
		order.push(id)
		node.children.sort(compare)
		node.children.forEach(child => visit(child, depth + 1))
	}

	roots.forEach(root => visit(root, 0))
	// Classes in a parent cycle are reached from no root; they are shown as roots.
	for (const id of byId.keys()) {
		if (!seen.has(id)) {
			roots.push(id)
			visit(id, 0)
		}
	}

	return { guidelineId, byId, roots, order }
}

/** The right of a class and where it comes from. */
export type Resolved = {
	right: PropertyRight
	/** Set on the class itself. */
	isSet: boolean
	/** The class it inherits from; undefined when it has the guideline's right or none. */
	from?: string
	/** It has the right of the guideline's rule. */
	fromGuideline?: boolean
}

export type Resolution = {
	/** The rule of the whole guideline, if there is one. */
	guidelineRule?: PropertyRight
	classes: Map<string, Resolved>
	/** Property rules per class: property id to right. */
	properties: Map<string, Map<string, PropertyRight>>
	/** Classes whose properties or any class below have a rule: the ring. */
	rulesBelow: Set<string>
}

/** Works out the right of every class of a guideline: the nearest rule wins, then the guideline's, else None. */
export function resolve(tree: ClassTree, rules: Rules): Resolution {
	const prefix = tree.guidelineId + SEP
	const classRules = new Map<string, PropertyRight>()
	const properties = new Map<string, Map<string, PropertyRight>>()
	let guidelineRule: PropertyRight | undefined
	rules.forEach((right, key) => {
		if (!key.startsWith(prefix)) return
		const target = keyTarget(key)
		if (!target.classId) {
			guidelineRule = right
			return
		}

		if (!target.propertyId) {
			classRules.set(target.classId, right)
			return
		}

		let props = properties.get(target.classId)
		if (!props) properties.set(target.classId, (props = new Map()))
		props.set(target.propertyId, right)
	})

	const classes = new Map<string, Resolved>()
	for (const id of tree.order) {
		const node = tree.byId.get(id)!
		const own = classRules.get(id)
		if (own !== undefined) {
			classes.set(id, { right: own, isSet: true })
			continue
		}

		const parent = node.parent ? classes.get(node.parent) : undefined
		if (parent && tree.byId.has(node.parent!))
			classes.set(id, { right: parent.right, isSet: false, from: parent.isSet ? node.parent ?? undefined : parent.from })
		else if (guidelineRule !== undefined) classes.set(id, { right: guidelineRule, isSet: false, fromGuideline: true })
		else classes.set(id, { right: PropertyRight.NONE, isSet: false })
	}

	const rulesBelow = new Set<string>()
	for (let i = tree.order.length - 1; i >= 0; i--) {
		const id = tree.order[i]
		const node = tree.byId.get(id)!
		const below = properties.has(id) || node.children.some(child => classRules.has(child) || rulesBelow.has(child))
		if (below) rulesBelow.add(id)
	}

	return { guidelineRule, classes, properties, rulesBelow }
}

const resolutions = new WeakMap<ClassTree, { rules: Rules; resolution: Resolution }>()

/** Like resolve, but works the tree out again only when its rules changed since the last call. */
export function resolveCached(tree: ClassTree, rules: Rules): Resolution {
	const cached = resolutions.get(tree)
	if (cached && sameRules(cached.rules, rules)) return cached.resolution
	const resolution = resolve(tree, rules)
	resolutions.set(tree, { rules, resolution })
	return resolution
}

/** The name of a class, else the last part of its identifier. */
export const className = (tree: ClassTree | undefined, classId: string) => tree?.byId.get(classId)?.name ?? lastSegment(classId)

/** Where an inherited class right comes from, for its tooltip; undefined when set on the class. */
export function sourceLabel(resolved: Resolved | undefined, tree: ClassTree, guidelineName: string) {
	if (resolved?.isSet) return undefined
	if (resolved?.from) return `From ${className(tree, resolved.from)}`
	return resolved?.fromGuideline ? `From ${guidelineName}` : 'Not set'
}

/** The right of a property: its own rule, else its class's. */
export function propertyRight(resolution: Resolution, classId: string, propertyId: string): { right: PropertyRight; isSet: boolean } {
	const own = resolution.properties.get(classId)?.get(propertyId)
	if (own !== undefined) return { right: own, isSet: true }
	return { right: resolution.classes.get(classId)?.right ?? PropertyRight.NONE, isSet: false }
}

/** How deep the path to a class is followed at most, against cycles in the parents. */
export const MAX_DEPTH = 200

/** The classes from the root down to the parent of a class. */
export function ancestors(tree: ClassTree, classId: string): string[] {
	const path: string[] = []
	let current = tree.byId.get(classId)?.parent
	while (current && tree.byId.has(current) && path.length < MAX_DEPTH) {
		path.unshift(current)
		current = tree.byId.get(current)?.parent ?? undefined
	}

	return path
}
