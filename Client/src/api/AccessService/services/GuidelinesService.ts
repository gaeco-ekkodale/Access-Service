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
import type { ClassificationDetailDTO } from '../models/ClassificationDetailDTO';
import type { ClassificationsListSet } from '../models/ClassificationsListSet';
import type { ClassPropertyDTO } from '../models/ClassPropertyDTO';
import type { GuidelineClassDTO } from '../models/GuidelineClassDTO';
import type { GuidelineDTO } from '../models/GuidelineDTO';
import type { GuidelineSearchDTO } from '../models/GuidelineSearchDTO';
import type { CancelablePromise } from '../core/CancelablePromise';
import { OpenAPI } from '../core/OpenAPI';
import { request as __request } from '../core/request';
export class GuidelinesService {
    /**
     * Retrieve property sets and properties of a classification.
     * An Endpoint to retrieve all property sets (with their properties) and standalone properties of a specific classification within a guideline.
     * @param guidelineId
     * @param classificationId
     * @returns ClassificationDetailDTO Success
     * @throws ApiError
     */
    public static getClassificationDetail(
        guidelineId: string,
        classificationId: string,
    ): CancelablePromise<ClassificationDetailDTO> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/Guidelines/{guidelineId}/classifications/{classificationId}/detail',
            path: {
                'guidelineId': guidelineId,
                'classificationId': classificationId,
            },
            errors: {
                400: `Bad Request`,
                401: `Unauthorized`,
                404: `Not Found`,
                500: `Server Error`,
            },
        });
    }
    /**
     * Retrieve classifications of a specific guideline.
     * An Endpoint to retrieve all classifications belonging to a specific guideline.
     * @param guidelineId
     * @returns ClassificationsListSet Success
     * @throws ApiError
     */
    public static getClassificationsByGuideline(
        guidelineId: string,
    ): CancelablePromise<ClassificationsListSet> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/Guidelines/{guidelineId}/classifications',
            path: {
                'guidelineId': guidelineId,
            },
            errors: {
                400: `Bad Request`,
                401: `Unauthorized`,
                404: `Not Found`,
                500: `Server Error`,
            },
        });
    }
    /**
     * The properties of a class of a guideline in guideline order, each once, with the property set it is listed in.
     * @param guidelineId
     * @param classificationId
     * @returns ClassPropertyDTO Success
     * @throws ApiError
     */
    public static getClassPropertiesAsync(
        guidelineId: string,
        classificationId: string,
    ): CancelablePromise<Array<ClassPropertyDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/Guidelines/{guidelineId}/classes/properties',
            path: {
                'guidelineId': guidelineId,
            },
            query: {
                'classificationId': classificationId,
            },
            errors: {
                400: `Bad Request`,
                401: `Unauthorized`,
                404: `Not Found`,
                500: `Server Error`,
            },
        });
    }
    /**
     * Every class of a guideline with its readable name (the guideline's label, else derived from the code), code and parent, ordered by identifier. The rights explorer builds the tree and works out the rights from it.
     * @param guidelineId
     * @returns GuidelineClassDTO Success
     * @throws ApiError
     */
    public static getGuidelineClassesAsync(
        guidelineId: string,
    ): CancelablePromise<Array<GuidelineClassDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/Guidelines/{guidelineId}/classes',
            path: {
                'guidelineId': guidelineId,
            },
            errors: {
                401: `Unauthorized`,
                404: `Not Found`,
                500: `Server Error`,
            },
        });
    }
    /**
     * Retrieve all guidelines.
     * An Endpoint to retrieve all available guidelines.
     * @returns GuidelineDTO Success
     * @throws ApiError
     */
    public static getGuidelines(): CancelablePromise<Array<GuidelineDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/Guidelines',
            errors: {
                401: `Unauthorized`,
                404: `Not Found`,
                500: `Server Error`,
            },
        });
    }
    /**
     * The classes whose name or code, and the class properties whose name or code, contain the text, ignoring case; each with the classes above its class, the root first. At most max of each (up to 2000); truncated says there were more.
     * @param text
     * @param max
     * @returns GuidelineSearchDTO Success
     * @throws ApiError
     */
    public static searchGuidelinesAsync(
        text: string,
        max: number,
    ): CancelablePromise<GuidelineSearchDTO> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/Guidelines/search',
            query: {
                'text': text,
                'max': max,
            },
            errors: {
                401: `Unauthorized`,
                500: `Server Error`,
            },
        });
    }
}
