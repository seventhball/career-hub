import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Observable } from 'rxjs';

export type SkillStatus = 'Unreviewed' | 'Verified' | 'Excluded';
export interface SkillTag { name: string; status: SkillStatus; }
export interface Role { company: string; title: string; startDate: string; endDate?: string | null; bullets: string[]; }
export interface Education { institution: string; degree?: string | null; endYear?: number | null; }
export interface MasterExperience { fullName?: string | null; roles: Role[]; education: Education[]; skills: SkillTag[]; }

export type WorkMode = 'Remote' | 'Hybrid' | 'Onsite';
export type Freshness = 'H2' | 'H24' | 'H48' | 'D7';
export interface SearchProfile {
  id: string; name: string; includeTitles: string[]; excludeTitles: string[];
  locations: string[]; workModes: WorkMode[]; minSalary?: number | null;
  freshness: Freshness; companyBlocklist: string[]; companyWatchlist: string[]; active: boolean;
}

export interface QaEntry { key: string; value: string; sensitive: boolean; custom: boolean; }

export interface JobListing {
  id: string; company: string; title: string; location: string; descriptionRaw: string;
  sourceUrl: string; sourcePlatform: string; isDirectAts: boolean; postedAt: string; staleRepost: boolean;
}

export interface JobMatch {
  id: string; jobListingId: string; fitScore: number; hardFilterPassed: boolean;
  hardFilterReasons: string[]; matchedStrengths: string[]; missingMandatory: string[];
  missingNiceToHave: string[]; recommendedResume: string; status: 'New' | 'Shortlisted' | 'Dismissed';
}

export interface MatchItem { match: JobMatch; job: JobListing; }

export interface FactCheckViolation { code: string; detail: string; }
export interface TailoredResume {
  id: string; jobListingId: string; fullName: string; summary: string;
  roles: Role[]; education: Education[]; verifiedSkills: string[];
  verificationPassed: boolean; violations: FactCheckViolation[];
  createdAt: string; approvedAt?: string | null;
}

export interface AtsLintReport {
  passed: boolean; nameInTop3Lines: boolean; zeroType3Fonts: boolean;
  zeroDashGlitches: boolean; pageCount: number; warnings: string[];
}

export interface OutreachMessage {
  id: string; jobListingId: string; tone: 'Direct' | 'Warm' | 'Executive';
  channel: 'ColdEmail' | 'LinkedInNote' | 'ReferralDm'; subject?: string | null; body: string;
}

export type ApplicationStage = 'Shortlisted' | 'Applied' | 'OutreachSent' | 'Screening' | 'Interview' | 'Offer' | 'Rejected';
export interface ApplicationRecord {
  id: string; jobListingId: string; company: string; title: string; sourceUrl: string;
  jdSnapshot: string; approvedResumeId?: string | null; stage: ApplicationStage;
  notes: string; createdAt: string; updatedAt: string;
}

@Injectable({ providedIn: 'root' })
export class JobPilotService {
  private http = inject(HttpClient);
  userId = 'local-user';

  private headers(): HttpHeaders {
    return new HttpHeaders({ 'X-User-Id': this.userId });
  }

  uploadResume(file: File): Observable<{ draft: MasterExperience; validation: string[] }> {
    const fd = new FormData();
    fd.append('file', file);
    return this.http.post<{ draft: MasterExperience; validation: string[] }>('/api/resume/upload', fd, { headers: this.headers() });
  }

  getMaster(): Observable<MasterExperience> {
    return this.http.get<MasterExperience>('/api/master-experience', { headers: this.headers() });
  }

  saveMaster(m: MasterExperience): Observable<MasterExperience> {
    return this.http.put<MasterExperience>('/api/master-experience', m, { headers: this.headers() });
  }

  listProfiles(): Observable<SearchProfile[]> {
    return this.http.get<SearchProfile[]>('/api/search-profiles', { headers: this.headers() });
  }

  createProfile(p: Partial<SearchProfile>): Observable<SearchProfile> {
    return this.http.post<SearchProfile>('/api/search-profiles', p, { headers: this.headers() });
  }

  deleteProfile(id: string): Observable<void> {
    return this.http.delete<void>(`/api/search-profiles/${id}`, { headers: this.headers() });
  }

  getVault(reveal = false): Observable<QaEntry[]> {
    return this.http.get<QaEntry[]>(`/api/qa-vault?reveal=${reveal}`, { headers: this.headers() });
  }

  saveVault(entries: QaEntry[]): Observable<void> {
    return this.http.put<void>('/api/qa-vault', entries, { headers: this.headers() });
  }

  runIngestion(source: string, boardId: string, companyName: string): Observable<any> {
    return this.http.post('/api/ingestion/run', { source, boardId, companyName }, { headers: this.headers() });
  }

  importJob(payload: { company: string; title: string; location: string; description: string; url: string }): Observable<any> {
    return this.http.post('/api/jobs/import', payload, { headers: this.headers() });
  }

  listJobs(): Observable<JobListing[]> {
    return this.http.get<JobListing[]>('/api/jobs', { headers: this.headers() });
  }

  runMatching(): Observable<{ scoredCount: number }> {
    return this.http.post<{ scoredCount: number }>('/api/matches/run', {}, { headers: this.headers() });
  }

  listMatches(): Observable<MatchItem[]> {
    return this.http.get<MatchItem[]>('/api/matches', { headers: this.headers() });
  }

  shortlistMatch(id: string): Observable<JobMatch> {
    return this.http.post<JobMatch>(`/api/matches/${id}/shortlist`, {}, { headers: this.headers() });
  }

  dismissMatch(id: string): Observable<JobMatch> {
    return this.http.post<JobMatch>(`/api/matches/${id}/dismiss`, {}, { headers: this.headers() });
  }

  tailorResume(jobId: string): Observable<TailoredResume> {
    return this.http.post<TailoredResume>(`/api/tailor/${jobId}`, {}, { headers: this.headers() });
  }

  updateTailored(id: string, summary: string, roles: Role[]): Observable<TailoredResume> {
    return this.http.put<TailoredResume>(`/api/tailor/${id}`, { summary, roles }, { headers: this.headers() });
  }

  approveTailored(id: string): Observable<TailoredResume> {
    return this.http.post<TailoredResume>(`/api/tailor/${id}/approve`, {}, { headers: this.headers() });
  }

  lintTailored(id: string): Observable<AtsLintReport> {
    return this.http.get<AtsLintReport>(`/api/tailor/${id}/lint`, { headers: this.headers() });
  }

  downloadExport(id: string, format: 'pdf' | 'docx'): void {
    this.http.get(`/api/tailor/${id}/export?format=${format}`, { headers: this.headers(), responseType: 'blob' })
      .subscribe(blob => {
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `tailored-resume.${format}`;
        a.click();
        URL.revokeObjectURL(url);
      });
  }

  generateOutreach(jobId: string, tone: 'Direct' | 'Warm' | 'Executive'): Observable<OutreachMessage[]> {
    return this.http.post<OutreachMessage[]>(`/api/outreach/${jobId}/generate?tone=${tone}`, {}, { headers: this.headers() });
  }

  getApplyPacket(jobId: string): Observable<any> {
    return this.http.get(`/api/apply-packet/${jobId}`, { headers: this.headers() });
  }

  markApplied(jobListingId: string, approvedResumeId?: string | null, notes?: string): Observable<ApplicationRecord> {
    return this.http.post<ApplicationRecord>('/api/applications', { jobListingId, approvedResumeId, notes }, { headers: this.headers() });
  }

  listApplications(): Observable<ApplicationRecord[]> {
    return this.http.get<ApplicationRecord[]>('/api/applications', { headers: this.headers() });
  }

  updateStage(id: string, stage: ApplicationStage): Observable<ApplicationRecord> {
    return this.http.patch<ApplicationRecord>(`/api/applications/${id}/stage`, { stage }, { headers: this.headers() });
  }

  updateNotes(id: string, notes: string): Observable<ApplicationRecord> {
    return this.http.patch<ApplicationRecord>(`/api/applications/${id}/notes`, { notes }, { headers: this.headers() });
  }
}
