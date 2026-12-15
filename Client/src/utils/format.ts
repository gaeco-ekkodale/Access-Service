// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

/** A count as written in the page, e.g. 1,418. */
export const formatCount = (count: number) => count.toLocaleString('en-US')

/** A count with its noun, e.g. 1 rule or 1,418 rules. */
export const plural = (count: number, one: string, many: string) => `${formatCount(count)} ${count === 1 ? one : many}`

/** The last part of an identifier, e.g. IfcWall of a buildingSMART URI. */
export const lastSegment = (id: string) => id.split(/[/#]/).pop() ?? id
