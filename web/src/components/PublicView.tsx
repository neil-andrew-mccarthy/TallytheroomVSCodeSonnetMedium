import type { CSSProperties, ReactNode } from 'react'

export interface Brand { name: string; brandColour: string; logoUrl: string | null }
export interface Block { type: string; title: string | null; text: string | null }
export interface Hero { imageUrl: string | null; headline: string | null; subheadline: string | null }

/** Black or white, whichever reads better on the organisation's colour. */
export function onColour(hex: string) {
  const [r, g, b] = [1, 3, 5].map((i) => {
    const c = parseInt(hex.slice(i, i + 2), 16) / 255
    return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4
  })
  const luminance = 0.2126 * r + 0.7152 * g + 0.0722 * b
  const white = 1.05 / (luminance + 0.05)
  const dark = (luminance + 0.05) / 0.059 // --color-text has a luminance of about 0.009
  return white >= dark ? 'var(--color-white)' : 'var(--color-text)'
}

export const brandButton = (colour: string): CSSProperties => ({ backgroundColor: colour, color: onColour(colour) })

export function PublicLayout({ brand, children }: { brand?: Brand; children: ReactNode }) {
  return (
    <div className="flex min-h-screen flex-col">
      <main className="mx-auto w-full max-w-[640px] flex-1 px-4 py-6">
        {brand && (
          <div className="mb-5 flex items-center gap-3">
            {brand.logoUrl && <img src={brand.logoUrl} alt="" className="h-10 w-auto" />}
            <span className="font-semibold">{brand.name}</span>
          </div>
        )}
        {children}
      </main>
      <footer className="bg-gradient-brand p-3 text-center text-base font-bold text-text">Powered by TallyTheRoom</footer>
    </div>
  )
}

const headings: Record<string, string> = {
  description: 'About this course', agenda: 'Agenda', trainer: 'Your trainer', location: 'Location', faq: 'Questions',
}

export function EventContent({ title, hero, blocks, facts }: { title: string; hero: Hero; blocks: Block[]; facts: string }) {
  return (
    <>
      {hero.imageUrl && (
        <img src={hero.imageUrl} alt="" width={640} height={320} fetchPriority="high"
          className="mb-5 aspect-[2/1] w-full rounded-card object-cover" />
      )}
      <h1 className="text-3xl font-bold">{hero.headline || title}</h1>
      {hero.subheadline && <p className="mt-2 text-lg text-secondary">{hero.subheadline}</p>}
      <p className="mt-3 font-medium">{facts}</p>
      {blocks.filter((block) => block.text?.trim()).map((block, i) => (
        <section key={i} className="mt-6">
          <h2 className="text-xl font-semibold">{block.title || headings[block.type]}</h2>
          <p className="mt-2 whitespace-pre-line">{block.text}</p>
        </section>
      ))}
    </>
  )
}
