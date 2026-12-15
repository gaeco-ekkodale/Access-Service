// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { OpenAPI as AccessAPI } from './api/AccessService/core/OpenAPI'
import { useAuth } from 'react-oidc-context'
import { Route, Routes } from 'react-router-dom'
import { useEffect } from 'react'
import { accessToken, retryAfterRenew, setUser } from './auth/accessToken'
import { ThemeProvider } from '@emotion/react'
import { CssBaseline } from '@mui/material'
import { baseTheme } from './styles/muiThemes'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import RightsPage from './features/Rights/RightsPage'
import ConsumptionProgressSnackbar from './features/ConsumptionProgress/ConsumptionProgressSnackbar'
import './index.css'

const queryClient = new QueryClient({
	defaultOptions: { queries: { retry: retryAfterRenew }, mutations: { retry: retryAfterRenew } },
})

AccessAPI.BASE = import.meta.env.VITE_ACCESS_SERVICE_API_URL
AccessAPI.TOKEN = accessToken

function App() {
	const auth = useAuth()
	const token = auth.user?.access_token

	// Set during render, so the first queries of the children already find the user.
	setUser(auth.user)

	// What failed for want of a token is read again with the new one.
	useEffect(() => {
		if (token) void queryClient.refetchQueries({ type: 'active', predicate: query => query.state.status === 'error' })
	}, [token])

	return (
		<div className='h-full'>
			<Routes>
				<Route
					path='/*'
					element={
						<ThemeProvider theme={baseTheme}>
							<CssBaseline />
							<QueryClientProvider client={queryClient}>
								<ConsumptionProgressSnackbar />
								<RightsPage />
							</QueryClientProvider>
						</ThemeProvider>
					}
				/>
			</Routes>
		</div>
	)
}

export default App
