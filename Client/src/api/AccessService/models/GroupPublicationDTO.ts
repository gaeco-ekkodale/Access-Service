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
import { RightsPublicationState } from './RightsPublicationState';
/**
 * The publication of the rights of one user group in the use case.
 */
export type GroupPublicationDTO = {
    /**
     * Gets or sets the user group identifier.
     */
    userGroupId: string;
    /**
     * Gets or sets what happens to its rights.
     */
    state: RightsPublicationState;
    /**
     * Gets or sets the classes published so far while state is Publishing.
     */
    published?: number | null;
    /**
     * Gets or sets the classes to publish while state is Publishing.
     */
    total?: number | null;
};

