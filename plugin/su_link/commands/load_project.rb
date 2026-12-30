require_relative 'base'

module SketchupLink
  module Commands
    # Creates a saved project in the active model in one undo step.
    # project.panel_containers is a tree: each container has "panels" and nested
    # "containers". Containers and panels keep their IDs, sizes, colors and
    # transformations (relative to the parent container).
    # Objects with the same IDs already in the model are replaced (without notifying
    # the server, so they are not deleted from PostgreSQL).
    # The project becomes the active project of the model: changes are synced to it
    # (SyncQueue) and new top-level containers created in SketchUp are added to it.
    class LoadProject < Base
      MAX_PANELS = 10_000
      MAX_DEPTH = 32

      def execute(request)
        require_keys(request, %i[command project session_token])
        authenticate(request)

        project = request[:project]
        raise ArgumentError, 'project must be a JSON object.' unless project.is_a?(Hash)

        validate_id!(project[:id], 'project id')

        containers = project[:panel_containers]
        raise ArgumentError, 'project.panel_containers must be a JSON array.' unless containers.is_a?(Array)

        ids = []
        panel_count = validate_containers!(containers, ids, 1)
        raise ArgumentError, "A project cannot contain more than #{MAX_PANELS} panels." if panel_count > MAX_PANELS

        duplicates = ids.group_by(&:itself).select { |_id, items| items.length > 1 }.keys
        raise ArgumentError, "Duplicate IDs in the project: #{duplicates.first(5).join(', ')}." unless duplicates.empty?

        raw_drillings = project[:drillings] || []
        raise ArgumentError, 'project.drillings must be a JSON array.' unless raw_drillings.is_a?(Array)

        drillings_by_panel = Hash.new { |hash, key| hash[key] = [] }
        raw_drillings.each do |item|
          drilling = Drilling.from_hash(item)
          validate_id!(drilling.id, 'drilling id')
          drillings_by_panel[drilling.panel_id] << drilling
        end

        raw_cutouts = project[:cutouts] || []
        raise ArgumentError, 'project.cutouts must be a JSON array.' unless raw_cutouts.is_a?(Array)

        cutouts_by_panel = Hash.new { |hash, key| hash[key] = [] }
        raw_cutouts.each do |item|
          cutout = Cutout.from_hash(item)
          validate_id!(cutout.id, 'cutout id')
          cutouts_by_panel[cutout.panel_id] << cutout
        end

        model = Sketchup.active_model
        SketchupLink.observe_selection(model)
        registry = SketchupLink.object_registry
        created = []

        entities_to_replace = ids.map { |id| registry.find(id)&.entity(model) }.compact
        EditContext.exit_if_inside(model, entities_to_replace)

        model.start_operation("Load project #{project[:name]}", true)
        begin
          ProjectSync.activate(model, project[:id], project[:name])
          ids.each do |id|
            registry.delete(id, notify: false, start_operation: false) if registry.find(id)
          end
          containers.each do |data|
            created << create_container(model, registry, data, nil, project[:id], drillings_by_panel, cutouts_by_panel)
          end
          model.commit_operation
        rescue StandardError
          model.abort_operation
          registry.reload_from_model(model)
          raise
        end

        response(
          'load_project',
          project_id: project[:id],
          objects: created.map { |container| ProjectSync.container_snapshot(container, model) }
        )
      end

      private

      def create_container(model, registry, data, parent, project_id, drillings_by_panel, cutouts_by_panel)
        container = PanelContainer.new(
          id: data[:id],
          name: data[:name],
          color: data[:color],
          project_id: parent ? nil : project_id,
          container_id: parent&.id
        )
        transformation = Geom::Transformation.new(data[:transformation]) if data[:transformation]
        container.create_sketchup_group(model, transformation: transformation)
        registry.add(container)
        parent&.register_container(container)

        data.fetch(:panels, []).each do |item|
          panel = Panel.new(
            id: item[:id],
            name: item[:name],
            x_mm: item.fetch(:x_mm, 0),
            y_mm: item.fetch(:y_mm, 0),
            z_mm: item.fetch(:z_mm, 0),
            width_mm: item[:width_mm],
            height_mm: item[:height_mm],
            thickness_mm: item[:thickness_mm],
            faces: item[:faces],
            container_id: container.id,
            create_geometry: false
          )
          panel_drillings = drillings_by_panel[panel.id]
          registry.set_panel_drillings(panel.id, panel_drillings, model) unless panel_drillings.empty?
          panel_cutouts = cutouts_by_panel[panel.id]
          registry.set_panel_cutouts(panel.id, panel_cutouts, model) unless panel_cutouts.empty?
          panel_transformation = Geom::Transformation.new(item[:transformation]) if item[:transformation]
          panel.sync_geometry(false, transformation: panel_transformation)
          registry.add(panel)
          container.register_panel(panel)
        end

        data.fetch(:containers, []).each do |child|
          create_container(model, registry, child, container, project_id, drillings_by_panel, cutouts_by_panel)
        end

        container
      end

      # Validates the tree, collects all IDs and returns the number of panels.
      def validate_containers!(containers, ids, depth)
        raise ArgumentError, "PanelContainers cannot be nested deeper than #{MAX_DEPTH} levels." if depth > MAX_DEPTH

        containers.sum do |container|
          raise ArgumentError, 'Each panel container must be a JSON object.' unless container.is_a?(Hash)

          validate_id!(container[:id], 'panel container id')
          ids << container[:id]
          unless container[:name].nil? || container[:name].is_a?(String)
            raise ArgumentError, "PanelContainer #{container[:id]}: name must be a string."
          end
          unless container[:color].nil? || container[:color].is_a?(String)
            raise ArgumentError, "PanelContainer #{container[:id]}: color must be a string."
          end
          validate_transformation!(container[:transformation], container[:id])

          panels = container.fetch(:panels, [])
          children = container.fetch(:containers, [])
          raise ArgumentError, "PanelContainer #{container[:id]}: panels must be a JSON array." unless panels.is_a?(Array)
          raise ArgumentError, "PanelContainer #{container[:id]}: containers must be a JSON array." unless children.is_a?(Array)

          panels.each do |panel|
            raise ArgumentError, 'Each panel must be a JSON object.' unless panel.is_a?(Hash)

            validate_id!(panel[:id], 'panel id')
            ids << panel[:id]
            unless panel[:name].nil? || panel[:name].is_a?(String)
              raise ArgumentError, "Panel #{panel[:id]}: name must be a string."
            end
            %i[width_mm height_mm thickness_mm].each { |name| validate_positive_number!(panel[name], name) }
            %i[x_mm y_mm z_mm].each { |name| validate_number!(panel.fetch(name, 0), name) }
            if panel[:faces]
              raise ArgumentError, "#{panel[:id]}: faces must be a JSON array." unless panel[:faces].is_a?(Array)

              panel[:faces].each do |face|
                raise ArgumentError, "#{panel[:id]}: each face must be a JSON object." unless face.is_a?(Hash)

                PanelFace.definition(face[:number])
                validate_positive_number!(face[:edge_mm], "faces[#{face[:number]}].edge_mm") unless face[:edge_mm].nil?
              end
            end
            validate_transformation!(panel[:transformation], panel[:id])
          end

          panels.length + validate_containers!(children, ids, depth + 1)
        end
      end

      def validate_transformation!(values, owner_id)
        return if values.nil?

        valid = values.is_a?(Array) && values.length == 16 &&
                values.all? { |value| value.is_a?(Numeric) && value.finite? }
        raise ArgumentError, "#{owner_id}: transformation must contain 16 finite numbers." unless valid
      end
    end
  end
end
