// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { TourPanel } from './Tour'

export const TOUR_KEY = 'access'
export const TOUR_MODULE_NAME = 'Access Rights'

/**
 * Describes this module and its place in gaeco - nothing beyond it. No pointers to other
 * modules or to tools outside the platform.
 *
 * Kept as data, not JSX, so the wording can be revised without touching a component.
 */
export const TOUR_PANELS: TourPanel[] = [
	{
		title: 'Who sees what',
		body: 'Here you decide which parts of the data model a group may see and change, within one use case. Choose the use case at the top and a group on the left; the groups come from Keycloak.',
	},
	{
		title: 'Rights on guidelines and classes',
		body: 'At the start a group has No access. A right on a guideline holds for all its classes, also those that come later; a right on a class holds for every class below it, unless a lower class says otherwise; a property set differently wins over its class. The nearest rule wins.',
	},
	{
		title: 'Three columns',
		body: 'Every row shows its right in one of three columns: solid where it is set, light where it is inherited – hover it to see from where. Hover a row to choose another right; the round arrow lets it inherit again. A ring marks rights set further down.',
	},
	{
		title: 'Find and set many',
		body: 'The search finds classes and properties and keeps the path to them. Set and Changed shorten the list. Tick rows to set several at once. On the right you see the chosen class and its properties by property set; Set all gives the same right to every property of a set.',
	},
	{
		title: 'Save when you are done',
		body: 'Changes are collected first. The number on top opens what changes, from what to what, and lets you undo single ones. Save sends them; at the bottom the page then says when the rights are applied. A new group starts with No access: give it Can view everywhere or copy another group.',
	},
]
