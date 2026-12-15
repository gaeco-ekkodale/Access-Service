// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

/* generated using openapi-typescript-codegen -- do not edit */
/* istanbul ignore file */
/* tslint:disable */
/* eslint-disable */
import type { UseCaseDTO } from '../models/UseCaseDTO';
import type { CancelablePromise } from '../core/CancelablePromise';
import { OpenAPI } from '../core/OpenAPI';
import { request as __request } from '../core/request';
export class UseCasesService {
    /**
     * Retrieve all use cases.
     * An Endpoint to retrieve all use cases, ordered by name.
     * @returns UseCaseDTO OK
     * @throws ApiError
     */
    public static getUseCases(): CancelablePromise<Array<UseCaseDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/UseCases',
            errors: {
                401: `Unauthorized`,
                500: `Internal Server Error`,
            },
        });
    }
}
