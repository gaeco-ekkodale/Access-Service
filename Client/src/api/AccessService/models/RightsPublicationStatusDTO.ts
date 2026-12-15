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
import type { GroupPublicationDTO } from './GroupPublicationDTO';
/**
 * Whose rights in a use case are not published yet. Saved rights are published right after the save, one event per class; a group no longer listed is published.
 */
export type RightsPublicationStatusDTO = {
    /**
     * Gets or sets whether the publication waits, e.g. until the guidelines and use cases have caught up after the service started; the groups stay listed meanwhile.
     */
    waiting: boolean;
    /**
     * Gets or sets why the publication waits, for the log and support; null if it does not.
     */
    waitingReason?: string | null;
    /**
     * Gets or sets the groups whose rights are not published yet.
     */
    groups: Array<GroupPublicationDTO>;
};

