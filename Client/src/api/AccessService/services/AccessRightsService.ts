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
import type { AccessRightDTO } from '../models/AccessRightDTO';
import type { AccessRightsExportDTO } from '../models/AccessRightsExportDTO';
import type { AccessRightsImportMode } from '../models/AccessRightsImportMode';
import type { AccessRightsImportResultDTO } from '../models/AccessRightsImportResultDTO';
import type { OrphanedAccessRightsDeletedDTO } from '../models/OrphanedAccessRightsDeletedDTO';
import type { RightsPublicationStatusDTO } from '../models/RightsPublicationStatusDTO';
import type { CancelablePromise } from '../core/CancelablePromise';
import { OpenAPI } from '../core/OpenAPI';
import { request as __request } from '../core/request';
export class AccessRightsService {
    /**
     * Deletes the orphaned access rights of a use case and user group, or of all when the query omits them.
     * @param useCaseId
     * @param userGroupId
     * @returns OrphanedAccessRightsDeletedDTO Success
     * @throws ApiError
     */
    public static deleteOrphanedAccessRightsAsync(
        useCaseId?: string | null,
        userGroupId?: string | null,
    ): CancelablePromise<OrphanedAccessRightsDeletedDTO> {
        return __request(OpenAPI, {
            method: 'DELETE',
            url: '/api/AccessRights/orphaned',
            query: {
                'useCaseId': useCaseId,
                'userGroupId': userGroupId,
            },
            errors: {
                401: `Unauthorized`,
                403: `Forbidden`,
                500: `Server Error`,
            },
        });
    }
    /**
     * Exports the rules of a use case and user group (file version 2), without the use case and user group, with the names of guidelines, classes and properties for reading. Rules whose class or property the guideline no longer has are left out.
     * @param useCaseId
     * @param userGroupId
     * @returns AccessRightsExportDTO Success
     * @throws ApiError
     */
    public static exportAccessRightsAsync(
        useCaseId: string,
        userGroupId: string,
    ): CancelablePromise<AccessRightsExportDTO> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/AccessRights/usecase/{useCaseId}/usergroup/{userGroupId}/export',
            path: {
                'useCaseId': useCaseId,
                'userGroupId': userGroupId,
            },
            errors: {
                401: `Unauthorized`,
                500: `Server Error`,
            },
        });
    }
    /**
     * Gets an access right by its ID.
     * @param id
     * @returns AccessRightDTO Success
     * @throws ApiError
     */
    public static getAccessRightAsync(
        id: string,
    ): CancelablePromise<AccessRightDTO> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/AccessRights/{id}',
            path: {
                'id': id,
            },
            errors: {
                401: `Unauthorized`,
                404: `Not Found`,
                500: `Server Error`,
            },
        });
    }
    /**
     * Gets access rights by use case ID.
     * @param useCaseId
     * @returns AccessRightDTO Success
     * @throws ApiError
     */
    public static getAccessRightsByUseCaseAsync(
        useCaseId: string,
    ): CancelablePromise<Array<AccessRightDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/AccessRights/usecase/{useCaseId}',
            path: {
                'useCaseId': useCaseId,
            },
            errors: {
                401: `Unauthorized`,
                500: `Server Error`,
            },
        });
    }
    /**
     * Gets access rights by use case ID, user group ID, and classification ID.
     * @param useCaseId
     * @param userGroupId
     * @param classificationId
     * @returns AccessRightDTO Success
     * @throws ApiError
     */
    public static getAccessRightsByUseCaseUserGroupClassificationAsync(
        useCaseId: string,
        userGroupId: string,
        classificationId: string,
    ): CancelablePromise<Array<AccessRightDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/AccessRights/usecase/{useCaseId}/usergroup/{userGroupId}/classification/{classificationId}',
            path: {
                'useCaseId': useCaseId,
                'userGroupId': userGroupId,
                'classificationId': classificationId,
            },
            errors: {
                401: `Unauthorized`,
                500: `Server Error`,
            },
        });
    }
    /**
     * Gets access rights by use case ID and user group ID, the orphaned ones with their orphanReason.
     * @param useCaseId
     * @param userGroupId
     * @returns AccessRightDTO Success
     * @throws ApiError
     */
    public static getAccessRightsByUseCaseUserGroupAsync(
        useCaseId: string,
        userGroupId: string,
    ): CancelablePromise<Array<AccessRightDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/AccessRights/usecase/{useCaseId}/usergroup/{userGroupId}',
            path: {
                'useCaseId': useCaseId,
                'userGroupId': userGroupId,
            },
            errors: {
                401: `Unauthorized`,
                500: `Server Error`,
            },
        });
    }
    /**
     * Gets access rights by user group ID.
     * @param userGroupId
     * @returns AccessRightDTO Success
     * @throws ApiError
     */
    public static getAccessRightsByUserGroupAsync(
        userGroupId: string,
    ): CancelablePromise<Array<AccessRightDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/AccessRights/usergroup/{userGroupId}',
            path: {
                'userGroupId': userGroupId,
            },
            errors: {
                401: `Unauthorized`,
                500: `Server Error`,
            },
        });
    }
    /**
     * Gets all access rights.
     * @returns AccessRightDTO Success
     * @throws ApiError
     */
    public static getAllAccessRightsAsync(): CancelablePromise<Array<AccessRightDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/AccessRights',
            errors: {
                401: `Unauthorized`,
                500: `Server Error`,
            },
        });
    }
    /**
     * Lists the user groups whose rights in the use case are saved but not published yet: queued, being published (classes published of total) or retried after a failure; waiting is true while the publication waits for the guidelines and use cases to catch up. An empty list means everything saved is published.
     * @param useCaseId
     * @returns RightsPublicationStatusDTO Success
     * @throws ApiError
     */
    public static getRightsPublicationStatusAsync(
        useCaseId: string,
    ): CancelablePromise<RightsPublicationStatusDTO> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/AccessRights/usecase/{useCaseId}/publication',
            path: {
                'useCaseId': useCaseId,
            },
            errors: {
                401: `Unauthorized`,
                500: `Server Error`,
            },
        });
    }
    /**
     * Imports a rights file into the use case and user group. A file of version 2 holds rules: Replace makes them all rules of the group, Merge sets them over the rules there are. A file of version 1 holds rights per property: they are turned into rules that give the same rights (Merge first lays them over the rights the group has now). Rules and rights whose target no guideline holds are skipped.
     * @param useCaseId
     * @param userGroupId
     * @param mode
     * @param requestBody
     * @returns AccessRightsImportResultDTO Success
     * @throws ApiError
     */
    public static importAccessRightsAsync(
        useCaseId: string,
        userGroupId: string,
        mode: AccessRightsImportMode,
        requestBody: AccessRightsExportDTO,
    ): CancelablePromise<AccessRightsImportResultDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/AccessRights/usecase/{useCaseId}/usergroup/{userGroupId}/import',
            path: {
                'useCaseId': useCaseId,
                'userGroupId': userGroupId,
            },
            query: {
                'mode': mode,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Bad Request`,
                401: `Unauthorized`,
                403: `Forbidden`,
                404: `Not Found`,
                500: `Server Error`,
            },
        });
    }
}
