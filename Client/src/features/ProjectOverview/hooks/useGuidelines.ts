// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useQuery } from '@tanstack/react-query'
import { GUIDELINES_KEY } from '../../Rights/queries'
import { GuidelinesService } from '../../../api/AccessService'

/** The guidelines of the projection; the progress snackbar refetches them once one has arrived. */
export function useGuidelines() {
	return useQuery({
		queryKey: [GUIDELINES_KEY],
		queryFn: () => GuidelinesService.getGuidelines(),
		staleTime: 5 * 60 * 1000,
	})
}
