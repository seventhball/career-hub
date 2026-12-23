import { Component, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  ApplicationRecord, ApplicationStage, AtsLintReport, JobPilotService,
  MasterExperience, MatchItem, OutreachMessage, QaEntry, SearchProfile,
  SkillStatus, TailoredResume
} from './jobpilot.service';

type Tab = 'master' | 'profiles' | 'feed' | 'tailor' | 'apply' | 'kanban';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './app.component.html',
  styleUrl: './app.component.css'
})
export class AppComponent implements OnInit {
  api = inject(JobPilotService);

  tab: Tab = 'master';
  toast = '';

  // Epic 1
  master: MasterExperience = { fullName: '', roles: [], education: [], skills: [] };
  newSkill = '';
  profiles: SearchProfile[] = [];
  profileForm = { name: 'Backend Roles', includeTitles: 'Backend, Engineer', excludeTitles: 'Intern', locations: 'Remote', freshness: 'D7' as const };
  vault: QaEntry[] = [];
  revealVault = false;
  newVaultKey = '';
  newVaultVal = '';
  newVaultSens = false;

  // Epic 2 & 3
  ingestSource = 'greenhouse';
  ingestBoard = 'stripe';
  ingestCompany = 'Stripe';
  importForm = { company: '', title: '', location: 'Remote', description: '', url: '' };
  matches: MatchItem[] = [];

  // Epic 4
  selectedJob: MatchItem | null = null;
  tailored: TailoredResume | null = null;
  lintReport: AtsLintReport | null = null;

  // Epic 5
  outreachTone: 'Direct' | 'Warm' | 'Executive' = 'Warm';
  outreach: OutreachMessage[] = [];
  applyPacket: any = null;
  applications: ApplicationRecord[] = [];
  stages: ApplicationStage[] = ['Shortlisted', 'Applied', 'OutreachSent', 'Screening', 'Interview', 'Offer', 'Rejected'];
  selectedApp: ApplicationRecord | null = null;

  ngOnInit(): void {
    this.loadAll();
  }

  notify(msg: string): void {
    this.toast = msg;
    setTimeout(() => { if (this.toast === msg) this.toast = ''; }, 4000);
  }

  loadAll(): void {
    this.api.getMaster().subscribe({ next: m => this.master = m, error: () => {} });
    this.api.listProfiles().subscribe({ next: p => this.profiles = p, error: () => {} });
    this.api.getVault(this.revealVault).subscribe({ next: v => this.vault = v, error: () => {} });
    this.api.listMatches().subscribe({ next: m => this.matches = m, error: () => {} });
    this.api.listApplications().subscribe({ next: a => this.applications = a, error: () => {} });
  }

  // ---- Epic 1
  onFileSelected(ev: Event): void {
    const input = ev.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    this.api.uploadResume(file).subscribe({
      next: res => { this.master = res.draft; this.notify('Resume parsed! Review skills and click Save.'); },
      error: err => this.notify(err.error?.errors?.[0] || 'Upload failed')
    });
  }

  cycleSkill(idx: number): void {
    const order: SkillStatus[] = ['Unreviewed', 'Verified', 'Excluded'];
    const cur = this.master.skills[idx].status;
    this.master.skills[idx].status = order[(order.indexOf(cur) + 1) % order.length];
  }

  addSkill(): void {
    const name = this.newSkill.trim();
    if (!name) return;
    this.master.skills.push({ name, status: 'Verified' });
    this.newSkill = '';
  }

  addSampleMaster(): void {
    this.master = {
      fullName: 'Sameer Candidate',
      roles: [{
        company: 'Acme Tech', title: 'Senior Backend Engineer', startDate: '2022-01-01', endDate: null,
        bullets: ['Built distributed .NET 8 microservices handling 50k req/min', 'Reduced PostgreSQL query latency by 35%']
      }],
      education: [{ institution: 'State University', degree: 'B.Tech Computer Science', endYear: 2020 }],
      skills: [
        { name: 'C#', status: 'Verified' }, { name: '.NET', status: 'Verified' },
        { name: 'PostgreSQL', status: 'Verified' }, { name: 'Angular', status: 'Verified' },
        { name: 'Oracle SQL', status: 'Excluded' }
      ]
    };
    this.saveMaster();
  }

  saveMaster(): void {
    this.api.saveMaster(this.master).subscribe({
      next: m => { this.master = m; this.notify('Master Experience saved!'); },
      error: err => this.notify(err.error?.errors?.join(', ') || 'Validation failed')
    });
  }

  createProfile(): void {
    const split = (s: string) => s.split(',').map(x => x.trim()).filter(Boolean);
    this.api.createProfile({
      name: this.profileForm.name,
      includeTitles: split(this.profileForm.includeTitles),
      excludeTitles: split(this.profileForm.excludeTitles),
      locations: split(this.profileForm.locations),
      workModes: ['Remote', 'Hybrid'],
      freshness: this.profileForm.freshness,
      active: true
    }).subscribe({
      next: () => { this.loadAll(); this.notify('Search profile created.'); },
      error: err => this.notify(err.error?.errors?.join(', ') || 'Failed')
    });
  }

  deleteProfile(id: string): void {
    this.api.deleteProfile(id).subscribe(() => this.loadAll());
  }

  toggleVaultReveal(): void {
    this.revealVault = !this.revealVault;
    this.api.getVault(this.revealVault).subscribe(v => this.vault = v);
  }

  addVaultEntry(): void {
    if (!this.newVaultKey.trim() || !this.newVaultVal.trim()) return;
    const updated = [...this.vault, { key: this.newVaultKey.trim(), value: this.newVaultVal.trim(), sensitive: this.newVaultSens, custom: true }];
    this.api.saveVault(updated).subscribe(() => {
      this.newVaultKey = ''; this.newVaultVal = '';
      this.api.getVault(this.revealVault).subscribe(v => this.vault = v);
      this.notify('Q&A Vault saved (AES-256-GCM encrypted).');
    });
  }

  // ---- Epic 2 & 3
  syncAts(): void {
    this.api.runIngestion(this.ingestSource, this.ingestBoard, this.ingestCompany).subscribe({
      next: res => { this.notify(`Synced ${res.created} new, ${res.merged} merged (${res.deadLettered} failed).`); this.runMatching(); },
      error: err => this.notify(err.error?.error || 'Ingestion failed')
    });
  }

  importJob(): void {
    this.api.importJob(this.importForm).subscribe({
      next: () => {
        this.importForm = { company: '', title: '', location: 'Remote', description: '', url: '' };
        this.notify('Job imported! Running match scoring...');
        this.runMatching();
      },
      error: err => this.notify(err.error?.error || 'Import failed')
    });
  }

  runMatching(): void {
    this.api.runMatching().subscribe({
      next: res => { this.api.listMatches().subscribe(m => this.matches = m); this.notify(`Scored ${res.scoredCount} jobs.`); },
      error: err => this.notify(err.error?.error || 'Save Master Experience first!')
    });
  }

  shortlist(item: MatchItem): void {
    this.api.shortlistMatch(item.match.id).subscribe(() => {
      item.match.status = 'Shortlisted';
      this.notify(`Shortlisted ${item.job.title}`);
    });
  }

  dismiss(item: MatchItem): void {
    this.api.dismissMatch(item.match.id).subscribe(() => {
      this.matches = this.matches.filter(m => m.match.id !== item.match.id);
    });
  }

  // ---- Epic 4
  openTailor(item: MatchItem): void {
    this.selectedJob = item;
    this.lintReport = null;
    this.tab = 'tailor';
    this.api.tailorResume(item.job.id).subscribe({
      next: t => this.tailored = t,
      error: err => this.notify(err.error?.error || 'Could not tailor resume')
    });
  }

  saveTailoredEdits(): void {
    if (!this.tailored) return;
    this.api.updateTailored(this.tailored.id, this.tailored.summary, this.tailored.roles).subscribe({
      next: t => { this.tailored = t; this.notify(t.verificationPassed ? 'Fact check passed!' : 'Fact check flagged violations.'); },
      error: err => this.notify(err.error?.error || 'Save failed')
    });
  }

  approveTailored(): void {
    if (!this.tailored) return;
    this.api.approveTailored(this.tailored.id).subscribe({
      next: t => { this.tailored = t; this.notify('Resume approved & locked!'); },
      error: err => this.notify(err.error?.error || 'Approval failed')
    });
  }

  runLint(): void {
    if (!this.tailored) return;
    this.api.lintTailored(this.tailored.id).subscribe(r => this.lintReport = r);
  }

  // ---- Epic 5
  openApply(item: MatchItem): void {
    this.selectedJob = item;
    this.tab = 'apply';
    this.api.getApplyPacket(item.job.id).subscribe(p => {
      this.applyPacket = p;
      this.outreach = p.outreach || [];
    });
  }

  generateOutreach(): void {
    if (!this.selectedJob) return;
    this.api.generateOutreach(this.selectedJob.job.id, this.outreachTone).subscribe(msgs => {
      this.outreach = msgs;
      this.notify('Generated 3 outreach drafts.');
    });
  }

  copyText(text: string): void {
    navigator.clipboard.writeText(text);
    this.notify('Copied to clipboard!');
  }

  markApplied(): void {
    if (!this.selectedJob) return;
    this.api.markApplied(this.selectedJob.job.id, this.tailored?.id, 'Applied via JobPilot').subscribe(() => {
      this.loadAll();
      this.notify('Marked as Applied on Kanban!');
      this.tab = 'kanban';
    });
  }

  appsForStage(stage: ApplicationStage): ApplicationRecord[] {
    return this.applications.filter(a => a.stage === stage);
  }

  moveStage(app: ApplicationRecord, stage: ApplicationStage): void {
    this.api.updateStage(app.id, stage).subscribe(updated => {
      this.applications = this.applications.map(a => a.id === updated.id ? updated : a);
    });
  }

  saveNotes(app: ApplicationRecord): void {
    this.api.updateNotes(app.id, app.notes).subscribe(() => this.notify('Notes saved.'));
  }
}
