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
import Tooltip from '@mui/material/Tooltip'
import type { SxProps, Theme } from '@mui/material/styles'
import { ReactNode, useState } from 'react'

type OverflowTooltipProps = {
	/** The full text, shown on hover when it does not fit. */
	title: string
	children?: ReactNode
	sx?: SxProps<Theme>
}

/** A line of text cut with an ellipsis where it does not fit; hovering it then shows all of it. */
export default function OverflowTooltip({ title, children, sx }: OverflowTooltipProps) {
	const [cut, setCut] = useState(false)

	return (
		<Tooltip title={cut ? title : ''} disableInteractive placement='top-start'>
			<Box
				component='span'
				onMouseEnter={event => setCut(event.currentTarget.scrollWidth > event.currentTarget.clientWidth)}
				sx={[{ minWidth: 0, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }, ...(Array.isArray(sx) ? sx : [sx])]}
			>
				{children ?? title}
			</Box>
		</Tooltip>
	)
}
