// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import CheckIcon from '@mui/icons-material/Check'
import Box from '@mui/material/Box'
import Typography from '@mui/material/Typography'
import { ink } from './palette'

type Step = { title: string; text: string; done: boolean; aside?: string }

/**
 * Shown while there is nothing to grant: a right needs a group, the classes of a guideline and a use
 * case. Says which are there and how the missing ones arrive, from Access's own data only.
 */
export function NothingToGrant({ steps }: { steps: Step[] }) {
	const there = steps.filter(step => step.done).length
	const words = ['None', 'One', 'Two', 'All three']
	let open = 0

	return (
		<Box
			component='section'
			sx={{
				maxWidth: 760,
				bgcolor: 'background.paper',
				border: `1px solid ${ink.border}`,
				borderRadius: '14px',
				px: 4.25,
				py: 3.75,
				display: 'flex',
				flexDirection: 'column',
				gap: 2.25,
			}}
		>
			<Typography component='h1' sx={{ fontSize: 22, fontWeight: 700, color: ink.text }}>
				Nothing to grant yet
			</Typography>
			<Typography sx={{ fontSize: 14, color: ink.body, lineHeight: 1.55 }}>
				Rights are given to a group, on the classes of a guideline, within a use case.{' '}
				{there === 3 ? 'All three are there.' : `${words[there]} of the three ${there === 1 ? 'is' : 'are'} there.`}
			</Typography>
			{steps.map(step => {
				if (!step.done) open += 1
				return (
					<Box
						key={step.title}
						sx={theme => ({
							display: 'flex',
							gap: 1.75,
							alignItems: 'flex-start',
							px: 2,
							py: 1.75,
							borderRadius: '10px',
							border: `1px solid ${step.done ? ink.border : theme.palette.primary.main}`,
							bgcolor: step.done ? 'background.paper' : 'rgba(0,0,0,0.015)',
						})}
					>
						<Box
							sx={{
								width: 28,
								height: 28,
								flex: 'none',
								borderRadius: '14px',
								display: 'grid',
								placeItems: 'center',
								fontSize: 13,
								fontWeight: 700,
								...(step.done
									? { background: '#E8F2EC', color: '#1E6B45' }
									: { bgcolor: 'primary.main', color: 'primary.contrastText' }),
							}}
						>
							{step.done ? <CheckIcon sx={{ fontSize: 16 }} /> : open}
						</Box>
						<Box sx={{ flex: 1, minWidth: 0 }}>
							<Typography sx={{ fontSize: 14, fontWeight: 700, color: ink.text }}>{step.title}</Typography>
							<Typography sx={{ fontSize: 13, color: ink.muted, mt: '3px', lineHeight: 1.45 }}>{step.text}</Typography>
						</Box>
						{step.aside ? (
							<Typography sx={{ fontSize: 12.5, color: ink.muted, whiteSpace: 'nowrap' }}>{step.aside}</Typography>
						) : null}
					</Box>
				)
			})}
		</Box>
	)
}
