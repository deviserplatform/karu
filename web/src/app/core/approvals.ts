import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/**
 * Bodies of the approval API (approvals spec, design D4/D5/D6). Times are UTC ISO-8601 strings; nulls are explicit in
 * the record body. Status values are the request/step/assignment statuses the metadata block lists in `statuses`.
 */

/** One item of GET /api/approvals/pending: the caller's own decidable assignment and its record's display text. */
export interface PendingItem {
  assignmentId: number;
  requestId: number;
  /** Qualified definition name, e.g. `Catalogue.ProductApproval`. */
  definition: string;
  /** Qualified entity name, e.g. `Catalogue.Product`. */
  entity: string;
  /** The record's id as a number or string; an older runtime sends only this. */
  recordId: number | string;
  /** The record's key as text, for the detail link; absent on an older runtime (use `recordId`). */
  recordKey?: string;
  stepName: string;
  requestedAt: string;
  modelCommit: string;
  display: string;
}

export interface PendingPage {
  items: PendingItem[];
  total: number;
  page: number;
  size: number;
}

export interface RecordApprovalAssignment {
  assignmentId: number;
  approver: string;
  status: string;
  comment: string | null;
  decidedAt: string | null;
  /** True exactly when the pending list would show this assignment to the caller. */
  canDecide: boolean;
}

export interface RecordApprovalStep {
  stepNo: number;
  stepName: string;
  status: string;
  rule: string;
  activatedAt: string | null;
  completedAt: string | null;
  /** Empty for Waiting and Skipped steps. */
  assignments: RecordApprovalAssignment[];
}

export interface RecordApprovalRequest {
  requestId: number;
  definition: string;
  status: string;
  requestedAt: string;
  completedAt: string | null;
  requestedBy: string;
  modelCommit: string;
  steps: RecordApprovalStep[];
}

/** GET /api/approvals/record/<feature>/<Entity>/<id>: every run on the record, newest first. */
export interface RecordApprovals {
  items: RecordApprovalRequest[];
}

/** 200 body of POST /api/approvals/<assignmentId>/decision; `status` is the request status after progression. */
export interface DecisionResult {
  assignmentId: number;
  requestId: number;
  status: 'Pending' | 'Approved' | 'Rejected';
}

/** The approval endpoints. Errors reject with the HttpErrorResponse (body `{ errors: FieldError[] }`). */
@Injectable({ providedIn: 'root' })
export class ApprovalsClient {
  private http = inject(HttpClient);

  /** One page of the caller's pending approvals from the block's `dataEndpoint`. */
  pending(endpoint: string, page: number, size: number): Promise<PendingPage> {
    return firstValueFrom(this.http.get<PendingPage>(endpoint, { params: new HttpParams().set('page', page).set('size', size) }));
  }

  /** The approval runs of one record: the detail block's `dataEndpoint` plus `/<id>`. */
  forRecord(endpoint: string, id: number | string): Promise<RecordApprovals> {
    return firstValueFrom(this.http.get<RecordApprovals>(`${endpoint}/${encodeURIComponent(String(id))}`));
  }

  /** Decides one assignment. The URL is an API convention, as `commandEndpoint` is for commands. */
  decide(assignmentId: number, decision: string, comment: string): Promise<DecisionResult> {
    return firstValueFrom(this.http.post<DecisionResult>(`/api/approvals/${encodeURIComponent(String(assignmentId))}/decision`, { decision, comment }));
  }
}
