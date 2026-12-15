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
import type { AccessRuleChangesRequestDTO } from '../models/AccessRuleChangesRequestDTO';
import type { AccessRuleCommitResultDTO } from '../models/AccessRuleCommitResultDTO';
import type { AccessRulesDTO } from '../models/AccessRulesDTO';
import type { CancelablePromise } from '../core/CancelablePromise';
import { OpenAPI } from '../core/OpenAPI';
import { request as __request } from '../core/request';
export class AccessRulesService {
    /**
     * Sets and removes rules of a user group in a use case, in one transaction: a change with a right sets the rule of its guideline, class or class property; one without removes it, so the target inherits again. Rules not named stay. A guideline may have at most 500 class and property rules per group. The rights are then expanded and published, one event per class whose rights changed.
     * @param useCaseId
     * @param userGroupId
     * @param requestBody
     * @returns AccessRuleCommitResultDTO Success
     * @throws ApiError
     */
    public static commitAccessRulesAsync(
        useCaseId: string,
        userGroupId: string,
        requestBody: AccessRuleChangesRequestDTO,
    ): CancelablePromise<AccessRuleCommitResultDTO> {
        return __request(OpenAPI, {
            method: 'PATCH',
            url: '/api/AccessRules/usecase/{useCaseId}/usergroup/{userGroupId}',
            path: {
                'useCaseId': useCaseId,
                'userGroupId': userGroupId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Bad Request`,
                401: `Unauthorized`,
                403: `Forbidden`,
                500: `Server Error`,
            },
        });
    }
    /**
     * The rules of every user group in the use case: per guideline a default, and exceptions on classes (for the class and the classes below it) and on properties of a class. The nearest rule wins. isOrphaned marks a rule whose class or property the guideline no longer has; it is kept and applies again once its target returns.
     * @param useCaseId
     * @returns AccessRulesDTO Success
     * @throws ApiError
     */
    public static getAccessRulesAsync(
        useCaseId: string,
    ): CancelablePromise<AccessRulesDTO> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/AccessRules/usecase/{useCaseId}',
            path: {
                'useCaseId': useCaseId,
            },
            errors: {
                401: `Unauthorized`,
                500: `Server Error`,
            },
        });
    }
}
