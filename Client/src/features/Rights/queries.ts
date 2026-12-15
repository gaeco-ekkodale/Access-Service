// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useQueries, useQuery } from '@tanstack/react-query'
import { useMemo } from 'react'
import { AccessRulesService, GuidelineClassDTO, GuidelineDTO, GuidelinesService } from '../../api/AccessService'
import { ClassTree, buildTree } from './rules'

/** The first part of the query keys, so that a refetch names what it reads again. */
export const RULES_KEY = 'accessRules'
export const GUIDELINES_KEY = 'guidelines'
export const GUIDELINE_CLASSES_KEY = 'guidelineClasses'
export const CLASS_PROPERTIES_KEY = 'classProperties'
export const GUIDELINE_SEARCH_KEY = 'guidelineSearch'
export const USE_CASES_KEY = 'useCases'
export const USER_GROUPS_KEY = 'userGroup'

/** The rules of every group of a use case; read again after a save or an import. */
export function useRules(useCaseId?: string) {
	return useQuery({
		queryKey: [RULES_KEY, useCaseId],
		queryFn: () => AccessRulesService.getAccessRulesAsync(useCaseId!),
		enabled: !!useCaseId,
		staleTime: 30 * 1000,
	})
}

/** The tree of each class list, built once per list read. */
const builtTrees = new WeakMap<GuidelineClassDTO[], ClassTree>()

const treeOf = (guidelineId: string, classes: GuidelineClassDTO[]) => {
	let tree = builtTrees.get(classes)
	if (!tree) builtTrees.set(classes, (tree = buildTree(guidelineId, classes)))
	return tree
}

/**
 * The class tree of every guideline, each read once: ids, names, codes and parents. The progress
 * snackbar refetches them once a guideline has arrived.
 */
export function useClassTrees(guidelines: GuidelineDTO[]) {
	const results = useQueries({
		queries: guidelines.map(guideline => ({
			queryKey: [GUIDELINE_CLASSES_KEY, guideline.id],
			queryFn: () => GuidelinesService.getGuidelineClassesAsync(guideline.id!),
			enabled: !!guideline.id,
			staleTime: 10 * 60 * 1000,
		})),
	})

	const stamps = results.map(r => r.dataUpdatedAt).join(',')
	const trees = useMemo(
		() => {
			const map = new Map<string, ClassTree>()
			guidelines.forEach((guideline, i) => {
				const data = results[i]?.data
				if (guideline.id && data) map.set(guideline.id, treeOf(guideline.id, data))
			})
			return map
		},
		// Rebuilt when a list arrives or changes, not on every render.
		// eslint-disable-next-line react-hooks/exhaustive-deps
		[guidelines, stamps],
	)
	return { trees, isPending: results.some(r => r.isPending && r.fetchStatus !== 'idle'), isError: results.some(r => r.isError) }
}

/** The properties of one class with their property sets, read when the class is opened. */
export function useClassProperties(guidelineId?: string, classId?: string) {
	return useQuery({
		queryKey: [CLASS_PROPERTIES_KEY, guidelineId, classId],
		queryFn: () => GuidelinesService.getClassPropertiesAsync(guidelineId!, classId!),
		enabled: !!guidelineId && !!classId,
		staleTime: 10 * 60 * 1000,
	})
}

/** The properties of every guideline whose name or code contains the text, with their class. */
export function useSearch(text: string) {
	return useQuery({
		queryKey: [GUIDELINE_SEARCH_KEY, text],
		queryFn: () => GuidelinesService.searchGuidelinesAsync(text, 1000),
		enabled: text.length >= 3,
		staleTime: 5 * 60 * 1000,
	})
}
