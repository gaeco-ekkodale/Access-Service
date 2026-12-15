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
import ButtonBase from '@mui/material/ButtonBase'
import { useState } from 'react'
import { UserGroupDTO } from '../../api/AccessService'
import SearchField from '../../components/SearchField'
import { ink, tint } from './palette'
import { UnsavedDot } from './RightColumns'

type GroupListProps = {
	groups: UserGroupDTO[]
	selectedId?: string
	/** Groups with unsaved changes. */
	changed: ReadonlySet<string>
	onSelect: (groupId: string) => void
}

/** The groups of Keycloak; the one chosen is the one whose rights the page shows and sets. */
export default function GroupList({ groups, selectedId, changed, onSelect }: GroupListProps) {
	const [search, setSearch] = useState('')
	const wanted = search.trim().toLowerCase()
	const shown = wanted ? groups.filter(group => group.name.toLowerCase().includes(wanted)) : groups

	return (
		<Box component='nav' aria-label='Groups' sx={{ height: '100%', display: 'flex', flexDirection: 'column', minHeight: 0, p: 1.25 }}>
			<Box component='h2' sx={{ m: 0, px: 0.75, pt: 0.75, pb: 1.25, fontSize: 14, fontWeight: 700, color: ink.body }}>
				Groups
			</Box>
			<SearchField value={search} onChange={setSearch} placeholder='Find group' label='Find group' sx={{ mb: 1.25 }} />
			<Box sx={{ flex: 1, minHeight: 0, overflowY: 'auto' }}>
				{shown.map(group => {
					const current = group.id === selectedId
					return (
						<ButtonBase
							key={group.id}
							aria-current={current ? 'true' : undefined}
							onClick={() => onSelect(group.id)}
							sx={theme => ({
								width: '100%',
								justifyContent: 'flex-start',
								gap: 1,
								minHeight: 38,
								px: 1.25,
								mb: 0.25,
								borderRadius: '8px',
								textAlign: 'left',
								fontSize: 14,
								fontWeight: current ? 700 : 500,
								color: current ? 'primary.main' : ink.text,
								bgcolor: current ? tint(theme) : 'transparent',
								'&:hover': { bgcolor: current ? tint(theme) : '#F3F5F8' },
							})}
						>
							<Box component='span' sx={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
								{group.name}
							</Box>
							{changed.has(group.id) ? <UnsavedDot /> : null}
						</ButtonBase>
					)
				})}
				{shown.length === 0 ? <Box sx={{ px: 1.25, py: 1, fontSize: 13, color: ink.muted }}>No group matches</Box> : null}
			</Box>
		</Box>
	)
}
