// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { lastSegment } from '../../utils/format'
import { targetKey } from './rules'

/**
 * The names of the properties seen so far, from opened classes and search hits, so that the review
 * can name a staged property rule without reading its class again.
 */
const propertyNames = new Map<string, string>()

export function rememberProperty(guidelineId: string, classId: string, propertyId: string, name: string) {
	propertyNames.set(targetKey({ guidelineId, classId, propertyId }), name)
}

/** The name of a property, else the last part of its identifier. */
export function propertyName(key: string, propertyId: string) {
	return propertyNames.get(key) ?? lastSegment(propertyId)
}
